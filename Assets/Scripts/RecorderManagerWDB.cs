using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;
using EmotivUnityPlugin;
using UnityEngine.UI;
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using TMPro;
using SFB;
using XCharts.Runtime;
using Button = UnityEngine.UI.Button;
using Newtonsoft.Json;

#if UNITY_ANDROID
using UnityEngine.Android;
#endif

public class RecorderManagerWDB : MonoBehaviour
{
    #region Fields
    private bool _isEmotivUnityItfInitialized;
    EmotivUnityItf _eItf = EmotivUnityItf.Instance;
    DataStreamManager _dataStreamManager = DataStreamManager.Instance;

    // EEG Buffer
    private const int EEGSamplingRate = 128;
    private List<Dictionary<string, double[]>> _eegBuffer = new List<Dictionary<string, double[]>>();
    private object _eegBufferLock = new object();

    private float _elapsedTime;
    private bool _isDataStreamOpen = false;
    private readonly Dictionary<string, double[]> _dataDict = new Dictionary<string, double[]>();
    private const int MaxChartSamples = 50;
    
    //CQ and EG
    private float _lastCqEqUpdateTime = 0f;
    private const float CqEqUpdateInterval = 1f;
    
    //BP
    private float _lastBpUpdateTime = 0f;
    private const float BpUpdateInterval = 0.125f;

    // Multithread
    private Thread _dataCollectionThread;
    private Thread _chartUpdateThread;
    private Thread _jsonSaveThread;
    
    private ConcurrentQueue<DataPacket> _dataQueue = new ConcurrentQueue<DataPacket>();
    private ConcurrentQueue<ChartUpdatePacket> _chartQueue = new ConcurrentQueue<ChartUpdatePacket>();
    private ConcurrentQueue<JsonDataPacket> _jsonQueue = new ConcurrentQueue<JsonDataPacket>();
    
    private volatile bool _threadsRunning = false;
    private object _dataLock = new object();
    private DateTime _lastDataReceived;
    private const float DataTimeoutSeconds = 1f;

    private string dataNoBufFilePath;

    [SerializeField] public InputField HeadsetId;
    [SerializeField] public InputField RecordTitle;
    [SerializeField] public InputField RecordDescription;
    [SerializeField] public InputField MarkerValue;
    [SerializeField] public InputField MarkerLabel;

    [SerializeField] public LineChart EEG_Chart;
    [SerializeField] public LineChart PM_Chart;
    [SerializeField] public LineChart MOT_Chart;
    [SerializeField] public LineChart T7BP_Chart;
    [SerializeField] public LineChart T8BP_Chart;

    [SerializeField] public TextMeshProUGUI BatteryLvlText;
    [SerializeField] public TextMeshProUGUI CQText;
    [SerializeField] public TextMeshProUGUI CQT7Text;
    [SerializeField] public TextMeshProUGUI CQT8Text;
    [SerializeField] public TextMeshProUGUI EEGQText;
    [SerializeField] public TextMeshProUGUI EEGT7QText;
    [SerializeField] public TextMeshProUGUI EEGT8QText;
    [SerializeField] public Text MessageLog;
    
    #endregion

    #region Data Structures
    private class DataPacket
    {
        public float Timestamp;
        public Dictionary<string, double[]> EEGData;
        public Dictionary<string, double[]> MotionData;
        public Dictionary<string, double> PMData;
        public Dictionary<string, double> BPData;
        public Dictionary<string, double> CQData;
        public Dictionary<string, double> EQData;
    }

    private class ChartUpdatePacket
    {
        public string ChartType;
        public float Timestamp;
        public Dictionary<int, double[]> SeriesData;
    }

    private class JsonDataPacket
    {
        public float Timestamp;
        public Dictionary<string, object> Data;
    }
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
        InitCharts();
        _lastDataReceived = DateTime.Now;
        Time.fixedDeltaTime = 1f / 128f;

        if (!AppConfig.IsDataBufferUsing)
        {
            dataNoBufFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "data_nobuf.json");
            try
            {
                if (File.Exists(dataNoBufFilePath) && new FileInfo(dataNoBufFilePath).Length > 0)
                    File.Delete(dataNoBufFilePath);
            }
            catch (Exception ex)
            {
                Debug.LogError("Error clearing EEG JSON file: " + ex.Message);
            }
        }
    }

    void FixedUpdate()
    {
        _elapsedTime += Time.deltaTime;

        CheckButtonsInteractable();
        MessageLog.text = _eItf.MessageLog;

        if (!AppConfig.IsDataBufferUsing || !_isDataStreamOpen)
        {
            //_dataStreamManager.BandPowerDataReceived += OnDataReceived;
            //_dataStreamManager.EEGDataReceived += OnDataReceived;
            //_dataStreamManager.MotionDataReceived += OnDataReceived;
            //_dataStreamManager.PerfDataReceived += OnDataReceived;
            
            /*var jsonObject = new
            {
                timestamp = _elapsedTime,
                data = MessageLog.text
            };
            string json = JsonConvert.SerializeObject(jsonObject);
            File.AppendAllText(dataNoBufFilePath, json + Environment.NewLine);*/
            return;
            
            void OnDataReceived(object sender, ArrayList arrayList)
            {
                // Crea l'oggetto JSON con i dati dall'ArrayList
                var jsonObject = new
                {
                    timestamp = _elapsedTime,
                    type = sender,
                    bandPowerData = arrayList  // ArrayList viene serializzato come array JSON
                };
    
                // Serializza e appendi al file
                string json = JsonConvert.SerializeObject(jsonObject);
                File.AppendAllText(dataNoBufFilePath, json + Environment.NewLine);
            }
        }
        
        if ((DateTime.Now - _lastDataReceived).TotalSeconds > DataTimeoutSeconds)
        {
            Debug.LogWarning("No data received for " + DataTimeoutSeconds + " seconds. Exiting update.");
            return;
        }
        
        ProcessChartUpdates();
    }

    void OnApplicationQuit()
    {
        Debug.Log("Application ending after " + Time.time + " seconds");
        StopAllThreads();
        if (_isEmotivUnityItfInitialized)
            _eItf.Stop();
    }
    #endregion

    #region Thread Management
    private Thread _eegThread;
    private Thread _motionThread;
    private Thread _metricsThread;
    private Thread _powerThread;

    private void StartAllThreads()
    {
        if (_threadsRunning) return;

        _threadsRunning = true;
        _lastDataReceived = DateTime.Now;

        _eegThread = new Thread(EEGWorker);
        _eegThread.IsBackground = true;
        _eegThread.Start();

        _motionThread = new Thread(MotionWorker);
        _motionThread.IsBackground = true;
        _motionThread.Start();

        _metricsThread = new Thread(MetricsWorker);
        _metricsThread.IsBackground = true;
        _metricsThread.Start();

        _powerThread = new Thread(PowerWorker);
        _powerThread.IsBackground = true;
        _powerThread.Start();

        Debug.Log("All threads started");
    }

    private void StopAllThreads()
    {
        _threadsRunning = false;

        if (_eegThread != null && _eegThread.IsAlive)
            _eegThread.Join(1000);

        if (_motionThread != null && _motionThread.IsAlive)
            _motionThread.Join(1000);

        if (_metricsThread != null && _metricsThread.IsAlive)
            _metricsThread.Join(1000);

        if (_powerThread != null && _powerThread.IsAlive)
            _powerThread.Join(1000);

        Debug.Log("All threads stopped");
    }
    #endregion

    #region Thread Workers
    private void EEGWorker()
    {
        Debug.Log("EEG thread started");
        string filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "eeg_t7_t8_data.json");

        try
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
        catch (Exception ex)
        {
            Debug.LogError("Error clearing EEG JSON file: " + ex.Message);
        }

        while (_threadsRunning)
        {
            try
            {
                if (!AppConfig.IsDataBufferUsing)
                {
                    Thread.Sleep(10);
                    continue;
                }

                int samples = _eItf.GetNumberEEGSamples();
                if (samples <= 0)
                {
                    Thread.Sleep(5);
                    continue;
                }

                var eegData = new Dictionary<string, double[]>();
                foreach (var ele in _eItf.GetEEGChannels())
                {
                    string chanStr = ChannelStringList.ChannelToString(ele);
                    eegData[chanStr] = _eItf.GetEEGData(ele);
                }

                if (eegData.ContainsKey("TIMESTAMP") && eegData["TIMESTAMP"].Length > 0)
                {
                    // Aggiorna buffer EEG
                    lock (_eegBufferLock)
                    {
                        _eegBuffer.Add(eegData);
                    }

                    // Aggiorna grafico
                    if (eegData.ContainsKey("T7") && eegData.ContainsKey("T8"))
                    {
                        var chartPacket = new ChartUpdatePacket
                        {
                            ChartType = "EEG",
                            Timestamp = _elapsedTime,
                            SeriesData = new Dictionary<int, double[]>
                            {
                                { 0, eegData["T7"] },
                                { 1, eegData["T8"] }
                            }
                        };
                        _chartQueue.Enqueue(chartPacket);
                    }

                    // Salva JSON
                    var jsonObject = new
                    {
                        timestamp = _elapsedTime,
                        data = eegData
                    };
                    string json = JsonConvert.SerializeObject(jsonObject);
                    File.AppendAllText(filePath, json + Environment.NewLine);

                    _lastDataReceived = DateTime.Now;
                }

                Thread.Sleep(5);
            }
            catch (Exception ex)
            {
                Debug.LogError("EEG worker error: " + ex.Message);
            }
        }

        Debug.Log("EEG thread stopped");
    }

    private void MotionWorker()
    {
        Debug.Log("Motion thread started");
        string filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "motion_data.json");

        try
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
        catch (Exception ex)
        {
            Debug.LogError("Error clearing Motion JSON file: " + ex.Message);
        }

        while (_threadsRunning)
        {
            try
            {
                if (!AppConfig.IsDataBufferUsing)
                {
                    Thread.Sleep(10);
                    continue;
                }

                int samples = _eItf.GetNumberMotionSamples();
                if (samples <= 0)
                {
                    Thread.Sleep(5);
                    continue;
                }

                var motionData = new Dictionary<string, double[]>
                {
                    ["TIMESTAMP"] = _eItf.GetMotionData(Channel_t.CHAN_TIME_SYSTEM),
                    ["Q0"] = _eItf.GetMotionData(Channel_t.CHAN_Q0),
                    ["Q1"] = _eItf.GetMotionData(Channel_t.CHAN_Q1),
                    ["Q2"] = _eItf.GetMotionData(Channel_t.CHAN_Q2),
                    ["Q3"] = _eItf.GetMotionData(Channel_t.CHAN_Q3)
                };

                // Aggiorna grafico
                var chartPacket = new ChartUpdatePacket
                {
                    ChartType = "MOT",
                    Timestamp = _elapsedTime,
                    SeriesData = new Dictionary<int, double[]>
                    {
                        { 0, motionData["Q0"] },
                        { 1, motionData["Q1"] },
                        { 2, motionData["Q2"] },
                        { 3, motionData["Q3"] }
                    }
                };
                _chartQueue.Enqueue(chartPacket);

                // Salva JSON
                var jsonObject = new
                {
                    timestamp = _elapsedTime,
                    data = motionData
                };
                string json = JsonConvert.SerializeObject(jsonObject);
                File.AppendAllText(filePath, json + Environment.NewLine);

                _lastDataReceived = DateTime.Now;
                Thread.Sleep(5);
            }
            catch (Exception ex)
            {
                Debug.LogError("Motion worker error: " + ex.Message);
            }
        }

        Debug.Log("Motion thread stopped");
    }

    private void MetricsWorker()
    {
        Debug.Log("Metrics thread started");
        string filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "performance_metrics_data.json");

        try
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
        catch (Exception ex)
        {
            Debug.LogError("Error clearing PM JSON file: " + ex.Message);
        }

        while (_threadsRunning)
        {
            try
            {
                if (!AppConfig.IsDataBufferUsing)
                {
                    Thread.Sleep(10);
                    continue;
                }

                int samples = _eItf.GetNumberPMSamples();
                if (samples <= 0)
                {
                    Thread.Sleep(5);
                    continue;
                }

                var pmLists = _eItf.GetPMLists();
                if (pmLists.Count <= 2)
                {
                    Thread.Sleep(5);
                    continue;
                }

                var pmData = new Dictionary<string, double>
                {
                    ["TIMESTAMP"] = _eItf.GetPMData(pmLists[0]),
                    ["Attention"] = _eItf.GetPMData(pmLists[1]),
                    ["CognitiveStress"] = _eItf.GetPMData(pmLists[2])
                };

                // Aggiorna grafico
                var chartPacket = new ChartUpdatePacket
                {
                    ChartType = "PM",
                    Timestamp = _elapsedTime,
                    SeriesData = new Dictionary<int, double[]>
                    {
                        { 0, new[] { pmData["Attention"] } },
                        { 1, new[] { pmData["CognitiveStress"] } }
                    }
                };
                _chartQueue.Enqueue(chartPacket);

                // Salva JSON
                var jsonObject = new
                {
                    timestamp = _elapsedTime,
                    data = pmData
                };
                string json = JsonConvert.SerializeObject(jsonObject);
                File.AppendAllText(filePath, json + Environment.NewLine);

                _lastDataReceived = DateTime.Now;
                Thread.Sleep(5);
            }
            catch (Exception ex)
            {
                Debug.LogError("Metrics worker error: " + ex.Message);
            }
        }

        Debug.Log("Metrics thread stopped");
    }

    private void PowerWorker()
    {
        Debug.Log("Power thread started");
        string filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "band_power_data.json");

        try
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
        catch (Exception ex)
        {
            Debug.LogError("Error clearing BP JSON file: " + ex.Message);
        }

        while (_threadsRunning)
        {
            try
            {
                if (!AppConfig.IsDataBufferUsing)
                {
                    Thread.Sleep(10);
                    continue;
                }

                int samples = _eItf.GetNumberPowerBandSamples();
                if (samples <= 0)
                {
                    Thread.Sleep(5);
                    continue;
                }

                // Verifica se è passato abbastanza tempo (8Hz)
                if (_elapsedTime - _lastBpUpdateTime < BpUpdateInterval)
                {
                    Thread.Sleep(5);
                    continue;
                }

                var bpData = new Dictionary<string, double>
                {
                    ["TIMESTAMP"] = _eItf.GetBandPower(Channel_t.CHAN_TIME_SYSTEM, BandPowerType.Thetal),
                    ["T7_Theta"] = _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.Thetal),
                    ["T7_Alpha"] = _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.Alpha),
                    ["T7_BetaL"] = _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.BetalL),
                    ["T7_BetaH"] = _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.BetalH),
                    ["T7_Gamma"] = _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.Gamma),
                    ["T8_Theta"] = _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.Thetal),
                    ["T8_Alpha"] = _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.Alpha),
                    ["T8_BetaL"] = _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.BetalL),
                    ["T8_BetaH"] = _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.BetalH),
                    ["T8_Gamma"] = _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.Gamma)
                };

                _lastBpUpdateTime = _elapsedTime;

                // Aggiorna grafici
                var t7ChartPacket = new ChartUpdatePacket
                {
                    ChartType = "T7BP",
                    Timestamp = _elapsedTime,
                    SeriesData = new Dictionary<int, double[]>
                    {
                        { 0, new[] { bpData["T7_Theta"] } },
                        { 1, new[] { bpData["T7_Alpha"] } },
                        { 2, new[] { bpData["T7_BetaL"] } },
                        { 3, new[] { bpData["T7_BetaH"] } },
                        { 4, new[] { bpData["T7_Gamma"] } }
                    }
                };
                _chartQueue.Enqueue(t7ChartPacket);

                var t8ChartPacket = new ChartUpdatePacket
                {
                    ChartType = "T8BP",
                    Timestamp = _elapsedTime,
                    SeriesData = new Dictionary<int, double[]>
                    {
                        { 0, new[] { bpData["T8_Theta"] } },
                        { 1, new[] { bpData["T8_Alpha"] } },
                        { 2, new[] { bpData["T8_BetaL"] } },
                        { 3, new[] { bpData["T8_BetaH"] } },
                        { 4, new[] { bpData["T8_Gamma"] } }
                    }
                };
                _chartQueue.Enqueue(t8ChartPacket);

                // Salva JSON
                var jsonObject = new
                {
                    timestamp = _elapsedTime,
                    data = bpData
                };
                string json = JsonConvert.SerializeObject(jsonObject);
                File.AppendAllText(filePath, json + Environment.NewLine);

                _lastDataReceived = DateTime.Now;
                Thread.Sleep(5);
            }
            catch (Exception ex)
            {
                Debug.LogError("Power worker error: " + ex.Message);
            }
        }

        Debug.Log("Power thread stopped");
    }
    
    private void ProcessChartUpdates()
    {
        // Aggiorna grafici dalla coda
        int processedCount = 0;
        while (_chartQueue.TryDequeue(out ChartUpdatePacket packet) && processedCount < 10)
        {
            switch (packet.ChartType)
            {
                case "EEG":
                    foreach (var kvp in packet.SeriesData)
                        EEG_Chart.AddData(kvp.Key, kvp.Value);
                    break;
                case "MOT":
                    foreach (var kvp in packet.SeriesData)
                        MOT_Chart.AddData(kvp.Key, kvp.Value);
                    break;
                case "PM":
                    foreach (var kvp in packet.SeriesData)
                        PM_Chart.AddData(kvp.Key, kvp.Value);
                    break;
                case "T7BP":
                    foreach (var kvp in packet.SeriesData)
                        T7BP_Chart.AddData(kvp.Key, kvp.Value);
                    break;
                case "T8BP":
                    foreach (var kvp in packet.SeriesData)
                        T8BP_Chart.AddData(kvp.Key, kvp.Value);
                    break;
            }
            processedCount++;
        }

        // Gestisci Contact Quality e EEG Quality nel thread principale
        if (_elapsedTime - _lastCqEqUpdateTime >= CqEqUpdateInterval)
        {
            _lastCqEqUpdateTime = _elapsedTime;
        
            try
            {
                if (_eItf.GetNumberCQSamples() > 0)
                {
                    double battery = _eItf.GetContactQuality(Channel_t.CHAN_BATTERY_PERCENT);
                    double cqOverall = _eItf.GetContactQuality(Channel_t.CHAN_CQ_OVERALL);
                    double cqT7 = _eItf.GetContactQuality(Channel_t.CHAN_T7) * 25;
                    double cqT8 = _eItf.GetContactQuality(Channel_t.CHAN_T8) * 25;

                    BatteryLvlText.text = ((int)battery).ToString();
                    BatteryLvlText.color = GetStatusColor(battery);

                    CQText.text = ((int)cqOverall).ToString();
                    CQText.color = GetStatusColor(cqOverall);

                    CQT7Text.text = ((int)cqT7).ToString();
                    CQT7Text.color = GetStatusColor(cqT7);

                    CQT8Text.text = ((int)cqT8).ToString();
                    CQT8Text.color = GetStatusColor(cqT8);
                }

                if (_eItf.GetNumberEQSamples() > 0)
                {
                    double eqT7 = _eItf.GetEQ(Channel_t.CHAN_T7) * 25;
                    double eqT8 = _eItf.GetEQ(Channel_t.CHAN_T8) * 25;
                    double eqOverall = (eqT7 + eqT8) / 2.0;

                    EEGQText.text = ((int)eqOverall).ToString();
                    EEGQText.color = GetStatusColor(eqOverall);

                    EEGT7QText.text = ((int)eqT7).ToString();
                    EEGT7QText.color = GetStatusColor(eqT7);

                    EEGT8QText.text = ((int)eqT8).ToString();
                    EEGT8QText.color = GetStatusColor(eqT8);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("CQ/EQ update error: " + ex.Message);
            }
        }
    }
    #endregion
    
    #region Existing Methods

    private void ClearCharts()
    {
        EEG_Chart.ClearData();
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

        EEG_Chart.SetMaxCache(MaxChartSamples);
        EEG_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        EEG_Chart.EnsureChartComponent<YAxis>().axisName.name = "Amplitude (μV)";
        EEG_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        EEG_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        EEG_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00 μV";

        PM_Chart.SetMaxCache(MaxChartSamples / 4);
        PM_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        PM_Chart.EnsureChartComponent<YAxis>().axisName.name = "Att/CS (1)";
        PM_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        PM_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        PM_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00";

        MOT_Chart.SetMaxCache(MaxChartSamples / 4);
        MOT_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        MOT_Chart.EnsureChartComponent<YAxis>().axisName.name = "Quaternions (1)";
        MOT_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        MOT_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        MOT_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00";

        T7BP_Chart.SetMaxCache(MaxChartSamples / 5);
        T7BP_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        T7BP_Chart.EnsureChartComponent<YAxis>().axisName.name = "Power\n(μV²/Hz)";
        T7BP_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        T7BP_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        T7BP_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00 μV²/Hz";

        T8BP_Chart.SetMaxCache(MaxChartSamples / 5);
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
        Debug.Log("onQueryHeadsetBtnClick");
        _eItf.QueryHeadsets();
    }

    public void onCreateSessionBtnClick()
    {
        Debug.Log("onCreateSessionBtnClick");
        if (!_eItf.IsSessionCreated)
        {
            EmotivUnityItf.Instance.StartDataStream(new List<string> { "eq", "dev" }, HeadsetId.text);
        }
        else
        {
            UnityEngine.Debug.LogError("There is already an active session.");
        }
    }

    public void onStartDataStreamBtnClick()
    {
        Debug.Log("onStartDataStreamBtnClick");
        if (!_isDataStreamOpen)
        {
            EmotivUnityItf.Instance.SubscribeData(new List<string> {"eeg", "mot", "met", "pow" });
            _isDataStreamOpen = true;
            _elapsedTime = 0f;
            StartAllThreads();
        }
        else
        {
            UnityEngine.Debug.LogError("There is already an active data stream.");
        }
    }

    public void onStopDataStreamBtnClick()
    {
        Debug.Log("onStopSessionBtnClick");
        if (_isDataStreamOpen)
        {
            StopAllThreads();
            EmotivUnityItf.Instance.UnSubscribeData(new List<string> {"eeg", "mot", "met", "pow" });
            ClearCharts();
            _isDataStreamOpen = false;
        }
        else
        {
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
        }
        else
        {
            UnityEngine.Debug.LogError("Can not start a record because there is no active session or record title is empty.");
        }
    }

    public void onStopRecordBtnClick()
    {
        Debug.Log("onStopRecordBtnClick");
        _eItf.StopRecord();
    }

    public void onExportRecordBtnClick()
    {
        Debug.Log("onExportRecordBtnClick");
        string _recordId = _eItf.RecentRecord?.Uuid;
        if (string.IsNullOrEmpty(_recordId))
        {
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
    }

    public void onUpdateMarkerBtnClick()
    {
        Debug.Log("onUpdateMarkerBtnClick " + MarkerValue.text + ":" + MarkerLabel.text);
        _eItf.UpdateMarker();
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
