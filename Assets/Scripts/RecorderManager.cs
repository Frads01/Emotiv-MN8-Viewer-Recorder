using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;
using EmotivUnityPlugin;
using UnityEngine.UI;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using TMPro;
using SFB;
using XCharts.Runtime;
using Button = UnityEngine.UI.Button;
using Newtonsoft.Json;
using FftSharp;
using System.Numerics;

#if UNITY_ANDROID
using UnityEngine.Android;
#endif

public class RecorderManager : MonoBehaviour
{
    #region Fields
    private bool _isEmotivUnityItfInitialized;
    EmotivUnityItf _eItf = EmotivUnityItf.Instance;
    DataStreamManager _dataStreamManager = DataStreamManager.Instance;
    
    private const float EegSamplingRate = 128f;
    private const float MotionSamplingRate = 6.4f;
    private const float MetricsSamplingRate = 2f;
    private const float PowerSamplingRate = 8f;
    private const float colorTimeout = 1.0f;

    private Dictionary<string, object> _lastEegObj;
    private Dictionary<string, object> _lastMotionObj = new();
    private Dictionary<string, object> _lastMetricsObj = new();
    private Dictionary<string, object> _lastPowerObj = new();
    
    private readonly object _lastObjLock = new();

    private float _elapsedTime;
    private bool _isDataStreamOpen = false;
    private bool _isDeviceInfoStreamOpen = false;
    private const int MaxChartSamples = 128 * 2;
    private float _lastChartUpdateTime = -1f;
    private Queue<double> _t7Samples = new(Enumerable.Repeat(0.0, (int)EegSamplingRate));    
    private Queue<double> _t8Samples = new(Enumerable.Repeat(0.0, (int)EegSamplingRate)); 
    
    //CQ and EQ
    private float _lastDevInfoUpdateTime = 0f;
    private const float DevInfoRefreshRate = 1f;
    private int _lastBattery;
    private int _lastCqOverall;
    private int _lastCqT7;
    private int _lastCqT8;
    private int _lastEqT7;
    private int _lastEqT8;
    private int _lastEqOverall;

    // Multithread
    private volatile bool _threadsRunning = false;
    private DateTime _lastDataReceived;

    // Queue for main thread updates
    private readonly ConcurrentQueue<Action> _mainThreadActions = new();
    
    // File write locks
    private readonly object _eegFileLock = new();
    private readonly object _freqSpectrumLock = new();
    private readonly object _motionFileLock = new();
    private readonly object _metricsFileLock = new();
    private readonly object _powerFileLock = new();
    
    [Header("Chart Elements")]
    [SerializeField] public LineChart EEG_Chart;
    [SerializeField] public LineChart FS_Chart;
    [SerializeField] public LineChart PM_Chart;
    [SerializeField] public LineChart MOT_Chart;
    [SerializeField] public LineChart T7BP_Chart;
    [SerializeField] public LineChart T8BP_Chart;
    [SerializeField] public float ChartsRefreshRate = 30f; //Hz
    
    [Header("Input Fields")]
    [SerializeField] public InputField HeadsetId;
    [SerializeField] public InputField RecordTitle;
    [SerializeField] public InputField RecordDescription;
    [SerializeField] public InputField MarkerValue;
    [SerializeField] public InputField MarkerLabel;

    [Header("Text Elements")]
    [SerializeField] public TextMeshProUGUI BatteryLvlText;
    [SerializeField] public TextMeshProUGUI CQText;
    [SerializeField] public TextMeshProUGUI CQT7Text;
    [SerializeField] public TextMeshProUGUI CQT8Text;
    [SerializeField] public TextMeshProUGUI EEGQText;
    [SerializeField] public TextMeshProUGUI EEGT7QText;
    [SerializeField] public TextMeshProUGUI EEGT8QText;
    [SerializeField] public Text MessageLog;
    [SerializeField] public Image txtBox;
    
    // Event handlers
    private EventHandler<ArrayList> _eegHandler;
    private EventHandler<ArrayList> _motionHandler;
    private EventHandler<ArrayList> _metricsHandler;
    private EventHandler<ArrayList> _powerHandler;
    private Color _defaultTxtBoxColor;
    private Coroutine _colorCoroutine;
    
    #endregion

    #region Unity Lifecycle
    private void Awake()
    {
        if (MessageLog != null)
        {
            MessageLog.horizontalOverflow = HorizontalWrapMode.Wrap;
        }
    }

    void Start()
    {
        if (txtBox != null)
        {
            _defaultTxtBoxColor = txtBox.color;
        }

#if USE_EMBEDDED_LIB && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1)
        {
            _eItf.ProcessCallback(args[1]);
            return;
        }
#endif

        Debug.Log("SimpleExp: Start EmotivUnityItf for desktop " + AppConfig.AppUrl);
        _eItf.Init(
            AppConfig.ClientId,
            AppConfig.ClientSecret,
            AppConfig.AppName,
            AppConfig.AllowSaveLogToFile,
            AppConfig.IsDataBufferUsing,
            AppConfig.AppUrl
        );
        _eItf.Start();
        _isEmotivUnityItfInitialized = true;
        _lastDataReceived = DateTime.Now;
        InitCharts();
        Authorizer.Instance.RetryAuthorize();
        //Time.fixedDeltaTime = 1f / 50f;
        
        _dataStreamManager.DevDataReceived += OnDevDataReceived;
        _dataStreamManager.EQDataReceived += OnEQDataReceived;
        
        InitializeEventHandlers();
    }

    void FixedUpdate()
    {
        _elapsedTime += Time.deltaTime;
        CheckButtonsInteractable();
        // MessageLog.text = _eItf.MessageLog;

        if (AppConfig.IsDataBufferUsing)
        {
            // Data Buffer Not Used
        }

        // Process main thread actions
        if (_lastChartUpdateTime < 0 || _elapsedTime - _lastChartUpdateTime >= 1f / ChartsRefreshRate)
        {
            _lastChartUpdateTime = _elapsedTime;
            
            while (_mainThreadActions.TryDequeue(out Action action))
            {
                try
                {
                    action?.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogError("Error executing main thread action: " + ex.Message);
                }
            }
        }

        if (Time.time - _lastDevInfoUpdateTime >= DevInfoRefreshRate)
        {
            _lastDevInfoUpdateTime = Time.time;
        
            BatteryLvlText.text = _lastBattery.ToString("F0");
            BatteryLvlText.color = GetStatusColor(_lastBattery);
            CQText.text = _lastCqOverall.ToString("F0");
            CQText.color = GetStatusColor(_lastCqOverall);
            CQT7Text.text = _lastCqT7.ToString("F0");
            CQT7Text.color = GetStatusColor(_lastCqT7);
            CQT8Text.text = _lastCqT8.ToString("F0");
            CQT8Text.color = GetStatusColor(_lastCqT8);
        
            EEGQText.text = _lastEqOverall.ToString("F0");
            EEGQText.color = GetStatusColor(_lastEqOverall);
            EEGT7QText.text = _lastEqT7.ToString("F0");
            EEGT7QText.color = GetStatusColor(_lastEqT7);
            EEGT8QText.text = _lastEqT8.ToString("F0");
            EEGT8QText.color = GetStatusColor(_lastEqT8);
        }
    }

    void OnApplicationQuit()
    {
        Debug.Log("Application ending after " + Time.time + " seconds");
        UnsubscribeEventHandlers();
        _dataStreamManager.DevDataReceived -= OnDevDataReceived;
        _dataStreamManager.EQDataReceived -= OnEQDataReceived;
        StopAllThreads();
        if (_isEmotivUnityItfInitialized)
            _eItf.Stop();
    }
    
    void OnDevDataReceived(object sender, ArrayList e)
    {
        if (!_isDeviceInfoStreamOpen) return;
        
        _lastBattery = Convert.ToInt32(e[6]);
        _lastCqOverall = Convert.ToInt32(e[5]);
        _lastCqT7 = Convert.ToInt32(e[3]) * 25;
        _lastCqT8 = Convert.ToInt32(e[4]) * 25;
    }

    void OnEQDataReceived(object sender, ArrayList e)
    {
        if (!_isDeviceInfoStreamOpen) return;
        
        _lastEqT7 = Convert.ToInt32(e[4]) * 25;
        _lastEqT8 = Convert.ToInt32(e[5]) * 25;
        _lastEqOverall = (_lastEqT7 + _lastEqT8)/2;
    }
    #endregion

    #region Event Handler Management
    private void InitializeEventHandlers()
    {
        _eegHandler = (_, e) =>
        {
            var eegData = new Dictionary<string, object>
            {
                ["TIMESTAMP"] = e[0],
                ["T7"] = e[3],
                ["T8"] = e[4]
            };

            lock (_lastObjLock)
            {
                if (IsObjectEqualToLast(eegData, _lastEegObj)) return;
                _lastEegObj = new Dictionary<string, object>(eegData);
            }

            if (eegData.ContainsKey("T7") && eegData.ContainsKey("T8"))
            {
                double t7 = Convert.ToDouble(eegData["T7"]);
                double t8 = Convert.ToDouble(eegData["T8"]);
                Dictionary<string, List<(double freq, double value)>> freqValues = new()
                {
                    ["T7"] = new List<(double freq, double value)>(),
                    ["T8"] = new List<(double freq, double value)>()   
                };
                
                if (_t7Samples.Count >= EegSamplingRate) _t7Samples.Dequeue(); 
                _t7Samples.Enqueue(t7);
                
                if (_t8Samples.Count >= EegSamplingRate) _t8Samples.Dequeue(); 
                _t8Samples.Enqueue(t8);
                
                // Calcola spettro T7
                double[] t7Array = _t7Samples.ToArray();
                var window7 = new FftSharp.Windows.Hanning();
                window7.ApplyInPlace(t7Array);
                Complex[] spectrum7 = FftSharp.FFT.Forward(t7Array);
                double[] magnitude7 = FftSharp.FFT.Magnitude(spectrum7);

                // Calcola spettro T8
                double[] t8Array = _t8Samples.ToArray();
                var window8 = new FftSharp.Windows.Hanning();
                window8.ApplyInPlace(t8Array);
                Complex[] spectrum8 = FftSharp.FFT.Forward(t8Array);
                double[] magnitude8 = FftSharp.FFT.Magnitude(spectrum8);

                double[] freqs = FftSharp.FFT.FrequencyScale(magnitude7.Length, EegSamplingRate);

                // freqValues["T7"].Clear();
                // freqValues["T8"].Clear();
                
                // Filtra 0-50Hz per entrambi
                for (int i = 0; i < freqs.Length; i++)
                {
                    if (freqs[i] >= 0 && freqs[i] <= 50)
                    {
                        freqValues["T7"].Add((freqs[i], magnitude7[i]));
                        freqValues["T8"].Add((freqs[i], magnitude8[i]));
                    }
                }
                
                // Queue chart update for main thread
                _mainThreadActions.Enqueue(() =>
                {
                    EEG_Chart.AddData(0, t7);
                    EEG_Chart.AddData(1, t8);
                    EEG_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
                    
                    FS_Chart.ClearData();
                    for (var i = 0; i < freqValues["T7"].Count; i++)
                    {
                        FS_Chart.AddData(0, freqValues["T7"][i].value); 
                        FS_Chart.AddData(1, freqValues["T8"][i].value);
                    }
                });
                
                //SaveDataToJson(eegData, "eeg_data.json", _eegFileLock);
            }
        };

        _motionHandler = (_, e) =>
        {
            var motionData = new Dictionary<string, object>
            {
                ["TIMESTAMP"] = e[0],
                ["Q0"] = e[3],
                ["Q1"] = e[4],
                ["Q2"] = e[5],
                ["Q3"] = e[6]
            };

            lock (_lastObjLock)
            {
                if (IsObjectEqualToLast(motionData, _lastMotionObj)) return;
                _lastMotionObj = new Dictionary<string, object>(motionData);
            }

            if (motionData.ContainsKey("Q0") && motionData.ContainsKey("Q1") &&
                motionData.ContainsKey("Q2") && motionData.ContainsKey("Q3"))
            {
                double q0 = Convert.ToDouble(motionData["Q0"]);
                double q1 = Convert.ToDouble(motionData["Q1"]);
                double q2 = Convert.ToDouble(motionData["Q2"]);
                double q3 = Convert.ToDouble(motionData["Q3"]);
                
                _mainThreadActions.Enqueue(() =>
                {
                    MOT_Chart.AddData(0, q0);
                    MOT_Chart.AddData(1, q1);
                    MOT_Chart.AddData(2, q2);
                    MOT_Chart.AddData(3, q3);
                    MOT_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
                });
                
                //SaveDataToJson(motionData, "motion_data.json", _motionFileLock);
            }
        };

        _metricsHandler = (_, e) =>
        {
            var metricData = new Dictionary<string, object>
            {
                ["TIMESTAMP"] = e[0],
                ["attention"] = e[2],
                ["cognitiveStress"] = e[4]
            };

            lock (_lastObjLock)
            {
                if (IsObjectEqualToLast(metricData, _lastMetricsObj)) return;
                _lastMetricsObj = new Dictionary<string, object>(metricData);
            }

            if (metricData.ContainsKey("attention") && metricData.ContainsKey("cognitiveStress"))
            {
                double attention = Convert.ToDouble(metricData["attention"]);
                double cognitiveStress = Convert.ToDouble(metricData["cognitiveStress"]);
                
                _mainThreadActions.Enqueue(() =>
                {
                    PM_Chart.AddData(0, attention);
                    PM_Chart.AddData(1, cognitiveStress);
                    PM_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
                });
                
                //SaveDataToJson(metricData, "metrics_data.json", _metricsFileLock);
            }
        };

        _powerHandler = (_, e) =>
        {
            var powerData = new Dictionary<string, object>
            {
                ["TIMESTAMP"] = e[0],
                ["T7_Theta"] = e[1], ["T7_Alpha"] = e[2],
                ["T7_BetaL"] = e[3], ["T7_BetaH"] = e[4],
                ["T7_Gamma"] = e[5], ["T8_Theta"] = e[6],
                ["T8_Alpha"] = e[7], ["T8_BetaL"] = e[8],
                ["T8_BetaH"] = e[9], ["T8_Gamma"] = e[10]
            };

            lock (_lastObjLock)
            {
                if (IsObjectEqualToLast(powerData, _lastPowerObj)) return;
                _lastPowerObj = new Dictionary<string, object>(powerData);
            }

            if (powerData.ContainsKey("T7_Theta") && powerData.ContainsKey("T7_Alpha")
                && powerData.ContainsKey("T7_BetaL") && powerData.ContainsKey("T7_BetaH")
                && powerData.ContainsKey("T7_Gamma") && powerData.ContainsKey("T8_Theta")
                && powerData.ContainsKey("T8_Alpha") && powerData.ContainsKey("T8_BetaL")
                && powerData.ContainsKey("T8_BetaH") && powerData.ContainsKey("T8_Gamma"))
            {
                double t7Theta = Convert.ToDouble(powerData["T7_Theta"]);
                double t7Alpha = Convert.ToDouble(powerData["T7_Alpha"]);
                double t7BetaL = Convert.ToDouble(powerData["T7_BetaL"]);
                double t7BetaH = Convert.ToDouble(powerData["T7_BetaH"]);
                double t7Gamma = Convert.ToDouble(powerData["T7_Gamma"]);
                double t8Theta = Convert.ToDouble(powerData["T8_Theta"]);
                double t8Alpha = Convert.ToDouble(powerData["T8_Alpha"]);
                double t8BetaL = Convert.ToDouble(powerData["T8_BetaL"]);
                double t8BetaH = Convert.ToDouble(powerData["T8_BetaH"]);
                double t8Gamma = Convert.ToDouble(powerData["T8_Gamma"]);
                
                _mainThreadActions.Enqueue(() =>
                {
                    T7BP_Chart.AddData(0, t7Theta);
                    T7BP_Chart.AddData(1, t7Alpha);
                    T7BP_Chart.AddData(2, t7BetaL);
                    T7BP_Chart.AddData(3, t7BetaH);
                    T7BP_Chart.AddData(4, t7Gamma);
                    
                    T8BP_Chart.AddData(0, t8Theta);
                    T8BP_Chart.AddData(1, t8Alpha);
                    T8BP_Chart.AddData(2, t8BetaL);
                    T8BP_Chart.AddData(3, t8BetaH);
                    T8BP_Chart.AddData(4, t8Gamma);
                    
                    T7BP_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
                    T8BP_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
                });
                
                //SaveDataToJson(powerData, "power_data.json", _powerFileLock);
            }
        };
    }

    private void SubscribeEventHandlers()
    {
        _dataStreamManager.EEGDataReceived += _eegHandler;
        _dataStreamManager.MotionDataReceived += _motionHandler;
        _dataStreamManager.PerfDataReceived += _metricsHandler;
        _dataStreamManager.BandPowerDataReceived += _powerHandler;
    }

    private void UnsubscribeEventHandlers()
    {
        _dataStreamManager.EEGDataReceived -= _eegHandler;
        _dataStreamManager.MotionDataReceived -= _motionHandler;
        _dataStreamManager.PerfDataReceived -= _metricsHandler;
        _dataStreamManager.BandPowerDataReceived -= _powerHandler;
    }
    #endregion

    #region Thread Management
    private void StartAllThreads()
    {
        if (_threadsRunning) return;

        _threadsRunning = true;
        _lastDataReceived = DateTime.Now;
        
        // Subscribe to events
        SubscribeEventHandlers();

        Debug.Log("Event handlers subscribed");
    }

    private void StopAllThreads()
    {
        _threadsRunning = false;
        
        // Unsubscribe from events
        UnsubscribeEventHandlers();

        Debug.Log("Event handlers unsubscribed");
    }
    #endregion
    
    #region Internal Methods
    
    public void SetTxtBoxColor(Color color)
    {
        if (txtBox == null) return;

        if (_colorCoroutine != null)
        {
            StopCoroutine(_colorCoroutine);
        }

        txtBox.color = color;
        _colorCoroutine = StartCoroutine(ResetColorRoutine());
    }

    private IEnumerator ResetColorRoutine()
    {
        float elapsedTime = 0f;
        Color startColor = txtBox.color;

        while (elapsedTime < colorTimeout)
        {
            elapsedTime += Time.deltaTime;
            txtBox.color = Color.Lerp(startColor, _defaultTxtBoxColor, elapsedTime / colorTimeout);
            yield return null;
        }
        txtBox.color = _defaultTxtBoxColor;
        _colorCoroutine = null;
    }

    private bool IsObjectEqualToLast(Dictionary<string, object> data, Dictionary<string, object> lastData)
    {
        if (lastData == null || lastData.Count != data.Count)
            return false;

        foreach (var kvp in data)
        {
            if (!lastData.TryGetValue(kvp.Key, out var value) || !Equals(value, kvp.Value))
            {
                return false;
            }
        }

        return true;
    }
    
    private void SaveDataToJson(Dictionary<string, object> dataObj, string fileName, object fileLock)
    {
        var filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), fileName);

        try 
        {
            lock (fileLock)
            {
                var jsonObject = new
                {
                    timestamp = _elapsedTime,
                    data = dataObj
                };
                string json = JsonConvert.SerializeObject(jsonObject);
                File.AppendAllText(filePath, json + Environment.NewLine);
            }

            _lastDataReceived = DateTime.Now;
        } 
        catch (Exception ex) 
        {
            Debug.LogError($"Error saving to {fileName}: " + ex.Message);
        }
    }

    private void ClearCharts()
    {
        EEG_Chart.ClearData();
        FS_Chart.ClearData();
        PM_Chart.ClearData();
        MOT_Chart.ClearData();
        T7BP_Chart.ClearData();
        T8BP_Chart.ClearData();
    }

    private void ClearDevInfoBox()
    {
        CQText.text = "--";
        CQText.color = Color.black;
        CQT7Text.text = "--";
        CQT7Text.color = Color.black;
        CQT8Text.text = "--";
        CQT8Text.color = Color.black;
        EEGQText.text = "--";
        EEGQText.color = Color.black;
        EEGT7QText.text = "--";
        EEGT7QText.color = Color.black;
        EEGT8QText.text = "--";
        EEGT8QText.color = Color.black;
        BatteryLvlText.text = "--";
        BatteryLvlText.color = Color.black;
    }

    private void InitCharts()
    {
        ClearCharts();
        ClearDevInfoBox();

        EEG_Chart.SetMaxCache(MaxChartSamples); // 256 max samples
        EEG_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        EEG_Chart.EnsureChartComponent<YAxis>().axisName.name = "Amplitude (μV)";
        EEG_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        EEG_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        EEG_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00 μV";
        
        FS_Chart.SetMaxCache(50);
        FS_Chart.EnsureChartComponent<XAxis>().axisName.name = "Frequency\n(Hz)";
        FS_Chart.EnsureChartComponent<YAxis>().axisName.name = "Magnitude (1)";
        FS_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        FS_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} Hz";
        FS_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00";

        PM_Chart.SetMaxCache(MaxChartSamples / 16); // 256/16 = 16 max samples
        PM_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        PM_Chart.EnsureChartComponent<YAxis>().axisName.name = "Att/CS (1)";
        PM_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        PM_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        PM_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00";

        MOT_Chart.SetMaxCache(MaxChartSamples / 8); // 256/8 = 32 max samples
        MOT_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        MOT_Chart.EnsureChartComponent<YAxis>().axisName.name = "Quaternions (1)";
        MOT_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        MOT_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        MOT_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00";

        T7BP_Chart.SetMaxCache(MaxChartSamples / 4); // 256/4 = 64 max samples
        T7BP_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        T7BP_Chart.EnsureChartComponent<YAxis>().axisName.name = "Power\n(μV²/Hz)";
        T7BP_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        T7BP_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        T7BP_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00 μV²/Hz";

        T8BP_Chart.SetMaxCache(MaxChartSamples / 4); // 256/4 = 64 max samples
        T8BP_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        T8BP_Chart.EnsureChartComponent<YAxis>().axisName.name = "Power\n(μV²/Hz)";
        T8BP_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        T8BP_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        T8BP_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00 μV²/Hz";
    }

    private static Color GetStatusColor(double value)
    {
        return value switch
        {
            >= 0 and <= 20 => HexToColor("#AD1515"),
            > 20 and <= 50 => HexToColor("#C9B21A"),
            _ => HexToColor("#2BBA16")
        };
    }

    private static Color HexToColor(string hex)
    {
        return ColorUtility.TryParseHtmlString(hex, out var color) ? color : Color.black;
    }

    public void onQueryHeadsetBtnClick()
    {
        MessageLog.text = "Headset found.";
        Debug.Log("onQueryHeadsetBtnClick");
        _eItf.QueryHeadsets();
    }

    public void onCreateSessionBtnClick()
    {
        
        Debug.Log("onCreateSessionBtnClick");
        if (!_eItf.IsSessionCreated)
        {
            MessageLog.text = "Session created.";
            EmotivUnityItf.Instance.StartDataStream(new List<string> { "eq", "dev" }, HeadsetId.text);
            _isDeviceInfoStreamOpen = true;
        }
        else
        {
            MessageLog.text = "There is already an active session.";
            UnityEngine.Debug.LogError("There is already an active session.");
        }
    }

    public void onStartDataStreamBtnClick()
    {
        Debug.Log("onStartDataStreamBtnClick");
        if (!_isDataStreamOpen)
        {
            MessageLog.text = "Stream started.";
            EmotivUnityItf.Instance.SubscribeData(new List<string> {"eeg", "mot", "met", "pow" });
            _isDataStreamOpen = true;
            _elapsedTime = 0f;
            _lastChartUpdateTime = -1f/ChartsRefreshRate;
            StartAllThreads();
        }
        else
        {
            MessageLog.text = "There is already an active data stream.";
            UnityEngine.Debug.LogError("There is already an active data stream.");
        }
    }

    public void onStopDataStreamBtnClick()
    {
        Debug.Log("onStopDataStreamBtnClick");
        if (_isDataStreamOpen)
        {
            MessageLog.text = "Stream stopped.";
            StopAllThreads();
            EmotivUnityItf.Instance.UnSubscribeData(new List<string> {"eeg", "mot", "met", "pow" });
            ClearCharts();
            _isDataStreamOpen = false;
        }
        else
        {
            MessageLog.text = "There is no active data stream to stop.";
            UnityEngine.Debug.LogError("There is no active data stream to stop.");
        }
    }

    public void onStartRecordBtnClick()
    {
        
        Debug.Log("onStartRecordBtnClick " + RecordTitle.text + ":" + RecordDescription.text);
        if (_eItf.IsSessionCreated)
        {
            string recordTitle = RecordTitle.text;
            if (string.IsNullOrEmpty(recordTitle))
                recordTitle = "record_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");

            _eItf.StartRecord(recordTitle, RecordDescription.text);
            SetTxtBoxColor(Color.green);
            MessageLog.text = "Recording " + recordTitle + ":" + RecordDescription.text;
        }
        else
        {
            MessageLog.text = "Can not start a record because there is no active session or record title is empty.";
            UnityEngine.Debug.LogError("Can not start a record because there is no active session or record title is empty.");
        }
    }

    public void onStopRecordBtnClick()
    {
        MessageLog.text = "Recording stopped.";
        Debug.Log("onStopRecordBtnClick");
        SetTxtBoxColor(Color.red);
        _eItf.StopRecord();
    }

    public void onExportRecordBtnClick()
    {
        Debug.Log("onExportRecordBtnClick");
        string _recordId = _eItf.RecentRecord?.Uuid;
        if (string.IsNullOrEmpty(_recordId))
        {
            MessageLog.text = "The recordId is empty. Please export with a valid recordId.";
            UnityEngine.Debug.Log("The recordId is empty. Please export with a valid recordId.");
            return;
        }

        var folderPath = StandaloneFileBrowser.OpenFolderPanel(
            "Select Export Folder",
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            false)[0];

        List<string> recordsToExport = new List<string> { _recordId };
        string filename = RecordTitle.text == "" 
            ? "record_" + DateTime.Now.ToString("yyMMdd_HHmmss") 
            : RecordTitle.text + "_" + DateTime.Now.ToString("yyMMdd_HHmmss");

        folderPath = Path.Combine(folderPath, filename);
        Directory.CreateDirectory(folderPath);

        _eItf.ExportRecord(recordsToExport, folderPath, streamTypes: new List<string> { "EEG", "MOTION" }, "EDF");
        _eItf.ExportRecord(recordsToExport, folderPath, streamTypes: new List<string> { "EEG", "MOTION", "PM", "BP" }, format: "CSV", version: "V2", includeMarkerExtraInfos: true, includeDeprecatedPM: true);
        
        MessageLog.text = "Record exported to " + folderPath + ".";
    }

    public void onInjectMarkerBtnClick()
    {
        Debug.Log("onInjectMarkerBtnClick " + MarkerValue.text + ":" + MarkerLabel.text);
        String markerValue = MarkerValue.text;
        String markerLabel = MarkerLabel.text;
        if (string.IsNullOrEmpty(markerValue))
            markerValue = DateTime.Now.ToString("ss");
        if (string.IsNullOrEmpty(markerLabel))
            markerLabel = "Marker_" + markerValue;
        _eItf.InjectMarker(markerLabel, markerValue);
        SetTxtBoxColor(Color.blue);
        MessageLog.text="Marker injected: " + markerLabel + ":" + markerValue + ".";
    }

    public void onUpdateMarkerBtnClick()
    {
        Debug.Log("onUpdateMarkerBtnClick " + MarkerValue.text + ":" + MarkerLabel.text);
        _eItf.UpdateMarker();
        SetTxtBoxColor(Color.cyan);
        MessageLog.text="Marker updated.";
    }

    private void CheckButtonsInteractable()
    {
        Button startDataStreamBtn = GameObject.Find("SessionPart").transform.Find("startDataStreamBtn").GetComponent<Button>();
        Button stopDataStreamBtn = GameObject.Find("SessionPart").transform.Find("stopDataStreamBtn").GetComponent<Button>();
        Button createSessionBtn = GameObject.Find("SessionPart").transform.Find("createSessionBtn").GetComponent<Button>();
        Button queryHeadsetBtn = GameObject.Find("SessionPart").transform.Find("queryHeadset").GetComponent<Button>();
        Button startRecordBtn = GameObject.Find("RecordPart").transform.Find("startRecordBtn").GetComponent<Button>();
        Button stopRecordBtn = GameObject.Find("RecordPart").transform.Find("stopRecordBtn").GetComponent<Button>();
        Button exportRecordBtn = GameObject.Find("RecordPart").transform.Find("exportRecordBtn").GetComponent<Button>();
        Button injectMarkerBtn = GameObject.Find("RecordPart").transform.Find("injectMarkerBtn").GetComponent<Button>();
        Button updateMarkerBtn = GameObject.Find("RecordPart").transform.Find("updateMarkerBtn").GetComponent<Button>();

        createSessionBtn.interactable = _eItf.IsAuthorizedOK;
        startDataStreamBtn.interactable = _eItf.IsAuthorizedOK && _eItf.IsSessionCreated && !_isDataStreamOpen;
        stopDataStreamBtn.interactable = _eItf.IsAuthorizedOK && _eItf.IsSessionCreated && _isDataStreamOpen;
        queryHeadsetBtn.interactable = _eItf.IsAuthorizedOK;
        startRecordBtn.interactable = _eItf.IsSessionCreated && !_eItf.IsRecording;
        stopRecordBtn.interactable = _eItf.IsRecording;
        exportRecordBtn.interactable = _eItf.IsAuthorizedOK && !_eItf.IsRecording && !string.IsNullOrEmpty(_eItf.RecentRecord?.Uuid);
        injectMarkerBtn.interactable = _eItf.IsRecording;
        updateMarkerBtn.interactable = _eItf.IsRecording;
    }
    #endregion
}