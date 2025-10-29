using System.Collections.Generic;
using UnityEngine;
using EmotivUnityPlugin;
using UnityEngine.UI;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using TMPro;
using SFB;
using XCharts.Runtime;
using Button = UnityEngine.UI.Button;

#if UNITY_ANDROID
using UnityEngine.Android;
#endif

public class RecorderManager : MonoBehaviour
{
    private bool _isEmotivUnityItfInitialized; // the flag to check if EmotivUnityItf is initialized and start connecting to Cortex or not
    EmotivUnityItf _eItf = EmotivUnityItf.Instance;
    
    private float _timerEeg, _timerMot, _timerPm, _timerBp, _timerCq, _timerEq;
    
    private const float TimeUpdateEeg = 1f / 16f;  //128
    private const float TimeUpdateMot = 1f / 1.6f;   //6.4
    private const float TimeUpdatePm = 1f / 2f;    //2
    private const float TimeUpdateBp = 1f / 2f;    //8
    private const float TimeUpdateCq = 1f; 
    private const float TimeUpdateEq = 1f;

    private float _elapsedTime;
    private bool _isDataStreamOpen = false;

    private readonly Dictionary<string, double[]> _dataDict = new Dictionary<string, double[]>();

    private const int MaxChartSamples = 50;

    [SerializeField] public InputField  HeadsetId;   // headsetId
    [SerializeField] public InputField  RecordTitle;     // record Title
    [SerializeField] public InputField  RecordDescription;     // record description

    [SerializeField] public InputField  MarkerValue;     // marker value
    [SerializeField] public InputField  MarkerLabel;     // marker Label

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

    // Enable horizontal wrapping for MessageLog
    private void Awake()
    {
        if (MessageLog != null) {
            MessageLog.horizontalOverflow = HorizontalWrapMode.Wrap;
        }
    }

    void Start()
    {

#if USE_EMBEDDED_LIB && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1) {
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

        // Chart Init Settings
        InitCharts();
        
    }
    
    // Update is called once per frame
    void Update()
    {
        // Update Freqs for Graphs
        _timerEeg += Time.deltaTime;
        _timerMot += Time.deltaTime;
        _timerPm += Time.deltaTime;
        _timerBp += Time.deltaTime;
        _timerCq += Time.deltaTime;
        _timerEq += Time.deltaTime;
        
        _elapsedTime += Time.deltaTime;

        CheckButtonsInteractable();
        MessageLog.text = _eItf.MessageLog;
        if (!AppConfig.IsDataBufferUsing) return;
        
        // EEG
        if (_timerEeg >= TimeUpdateEeg && _eItf.GetNumberEEGSamples() > 0) {
            _timerEeg -= TimeUpdateEeg;
                
            foreach (var ele in _eItf.GetEEGChannels()) {
                string chanStr = ChannelStringList.ChannelToString(ele);
                _dataDict[chanStr] = _eItf.GetEEGData(ele);
            }

            if (_dataDict["T7"].Length > 0 && _dataDict["T8"].Length > 0)
            {
                EEG_Chart.AddData(0, _dataDict["T7"].Last());
                EEG_Chart.AddData(1, _dataDict["T8"].Last());
                EEG_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
            }
        }
        
        // MOTION
        if (_timerMot >= TimeUpdateMot && _eItf.GetNumberMotionSamples() > 0) {
            _timerMot -= TimeUpdateMot;

            var mq0 = _eItf.GetMotionData(Channel_t.CHAN_Q0).LastOrDefault();
            var mq1 = _eItf.GetMotionData(Channel_t.CHAN_Q1).LastOrDefault();
            var mq2 = _eItf.GetMotionData(Channel_t.CHAN_Q2).LastOrDefault();
            var mq3 = _eItf.GetMotionData(Channel_t.CHAN_Q3).LastOrDefault();

            if (mq0 != 0 || mq1 != 0 || mq2 != 0 || mq3 != 0)
            {
                MOT_Chart.AddData(0, mq0);
                MOT_Chart.AddData(1, mq1);
                MOT_Chart.AddData(2, mq2);
                MOT_Chart.AddData(3, mq3);
                MOT_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
            }
        }
            
        // PM data
        if (_timerPm >= TimeUpdatePm && _eItf.GetNumberPMSamples() > 0) {
            _timerPm -= TimeUpdatePm;

            var attentionValue = _eItf.GetPMData(_eItf.GetPMLists()[1]);
            var cognitiveStressValue = _eItf.GetPMData(_eItf.GetPMLists()[2]);

            if (attentionValue > 0 && cognitiveStressValue > 0)
            {
                PM_Chart.AddData(0, attentionValue); // Attention
                PM_Chart.AddData(1, cognitiveStressValue); // Cognitive Stress  
                PM_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
                
            }
        }
            
        // PB data
        if (_timerBp >= TimeUpdateBp && _eItf.GetNumberPowerBandSamples() > 0) {
            _timerBp -= TimeUpdateBp;

            T7BP_Chart.AddData(0, _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.Thetal));
            T7BP_Chart.AddData(1, _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.Alpha));
            T7BP_Chart.AddData(2, _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.BetalL));
            T7BP_Chart.AddData(3, _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.BetalH));
            T7BP_Chart.AddData(4, _eItf.GetBandPower(Channel_t.CHAN_T7, BandPowerType.Gamma));

            T8BP_Chart.AddData(0, _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.Thetal));
            T8BP_Chart.AddData(1, _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.Alpha));
            T8BP_Chart.AddData(2, _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.BetalL));
            T8BP_Chart.AddData(3, _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.BetalH));
            T8BP_Chart.AddData(4, _eItf.GetBandPower(Channel_t.CHAN_T8, BandPowerType.Gamma));
            
            T7BP_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
            T8BP_Chart.AddXAxisData(_elapsedTime.ToString("F2"));
            // _bpLabelToggle = !_bpLabelToggle;
        }
            
        // CQ data
        if (_timerCq >= TimeUpdateCq && _eItf.GetNumberCQSamples() > 0)
        {
            _timerCq -= TimeUpdateCq;
            
            var batteryInfo = _eItf.GetContactQuality(Channel_t.CHAN_BATTERY_PERCENT);
            BatteryLvlText.text = Mathf.RoundToInt((float)batteryInfo).ToString();
            BatteryLvlText.color = GetStatusColor(batteryInfo);

            var cqOverall = _eItf.GetContactQuality(Channel_t.CHAN_CQ_OVERALL);
            var cqT7 = _eItf.GetContactQuality(Channel_t.CHAN_T7)*25;
            var cqT8 = _eItf.GetContactQuality(Channel_t.CHAN_T8)*25;
            
            CQText.text = Mathf.RoundToInt((float)cqOverall).ToString();
            CQText.color = GetStatusColor(cqOverall);
            CQT7Text.text = Mathf.RoundToInt((float)cqT7).ToString();
            CQT7Text.color = GetStatusColor(cqT7);
            CQT8Text.text = Mathf.RoundToInt((float)cqT8).ToString();
            CQT8Text.color = GetStatusColor(cqT8);
        }

        // EQ data
        if (_timerEq >= TimeUpdateEq && _eItf.GetNumberEQSamples() > 0)
        {
            _timerEq -= TimeUpdateEq; 
            
            var eqT7 = _eItf.GetEQ(Channel_t.CHAN_T7)*25;
            var eqT8 = _eItf.GetEQ(Channel_t.CHAN_T8)*25;

            EEGQText.text = Mathf.RoundToInt((float) (eqT7+eqT8)/2 ).ToString();
            EEGQText.color = GetStatusColor((eqT7+eqT8)/2);
            EEGT7QText.text = Mathf.RoundToInt((float)eqT7).ToString();
            EEGT7QText.color = GetStatusColor(eqT7);
            EEGT8QText.text = Mathf.RoundToInt((float)eqT8).ToString();
            EEGT8QText.color = GetStatusColor(eqT8);

        }
    }
    
    /* Chart Functions */
    
    private string GetAxisLabel(ref int lastSecond)
    {
        var sec = Mathf.FloorToInt(_elapsedTime);
        if (sec != lastSecond)
        {
            lastSecond = sec;
            return sec.ToString(CultureInfo.InvariantCulture);
        }
        return "";
    }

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
        
        // EEG Chart Settings
        EEG_Chart.SetMaxCache(MaxChartSamples);
        EEG_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        EEG_Chart.EnsureChartComponent<YAxis>().axisName.name = "Amplitude (μV)";
        EEG_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        EEG_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        EEG_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00 μV";
        
        // PM Chart Settings
        PM_Chart.SetMaxCache(MaxChartSamples/4);
        PM_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        PM_Chart.EnsureChartComponent<YAxis>().axisName.name = "Att/CS (1)";
        PM_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        PM_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        PM_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00";
        
        // MOT Chart Settings
        MOT_Chart.SetMaxCache(MaxChartSamples/4);
        MOT_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        MOT_Chart.EnsureChartComponent<YAxis>().axisName.name = "Quaternions (1)";
        MOT_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        MOT_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        MOT_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00";
        
        // Bands Power Chart Settings
        T7BP_Chart.SetMaxCache(MaxChartSamples/5);
        T7BP_Chart.EnsureChartComponent<XAxis>().axisName.name = "Time\n(s)";
        T7BP_Chart.EnsureChartComponent<YAxis>().axisName.name = "Power\n(μV²/Hz)";
        T7BP_Chart.EnsureChartComponent<YAxis>().axisLabel.formatter = "{value}";
        T7BP_Chart.EnsureChartComponent<Tooltip>().titleFormatter = "{b} s";
        T7BP_Chart.EnsureChartComponent<Tooltip>().numericFormatter = "0.00 μV²/Hz";
        
        T8BP_Chart.SetMaxCache(MaxChartSamples/5);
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
        return ColorUtility.TryParseHtmlString(hex, out var color) ? color : Color.black; // fallback
    }

    /* Button Functions */
    
    public void onQueryHeadsetBtnClick() {
        Debug.Log("onQueryHeadsetBtnClick");
        _eItf.QueryHeadsets();
    }

    public void onCreateSessionBtnClick() {
        Debug.Log("onCreateSessionBtnClick");
        if (!_eItf.IsSessionCreated) {
            EmotivUnityItf.Instance.StartDataStream(new List<string> {"eq", "dev"},HeadsetId.text);
        }
        else {
            UnityEngine.Debug.LogError("There is already an active session."); 
        }
    }

    public void onStartDataStreamBtnClick()
    {
        Debug.Log("onStartDataStreamBtnClick");
        if (!_isDataStreamOpen)
        {
            EmotivUnityItf.Instance.SubscribeData(new List<string> { "eeg", "mot", "met", "pow" });
            _isDataStreamOpen = true;
            _elapsedTime = 0f;
        }
        else
        {
            UnityEngine.Debug.LogError("There is already an active data stream.");
        }
    }
    
    public void onStopDataStreamBtnClick() {
        Debug.Log("onStopSessionBtnClick");
        if (_isDataStreamOpen) {
            EmotivUnityItf.Instance.UnSubscribeData(new List<string> { "eeg", "mot", "met", "pow" });
            ClearCharts();
            _isDataStreamOpen = false;
        }
        else {
            UnityEngine.Debug.LogError("There is no active data stream to stop.");
        }
    }

    public void onStartRecordBtnClick() {
        Debug.Log("onStartRecordBtnClick " + RecordTitle.text + ":" + RecordDescription.text);
        if (_eItf.IsSessionCreated)
        {
            string recordTitle = RecordTitle.text;
            if (string.IsNullOrEmpty(recordTitle)) {
                recordTitle = "record_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            }

            _eItf.StartRecord(recordTitle, RecordDescription.text);
            
        }
        else {
            UnityEngine.Debug.LogError("Can not start a record because there is no active session or record title is empty.");
        }
    }

    public void onStopRecordBtnClick() {
        Debug.Log("onStopRecordBtnClick");
        _eItf.StopRecord();
    }

    // export record to desktop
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
        string filename;
        if (RecordTitle.text == "")
        {
            filename = "record_" + DateTime.Now.ToString("yyMMdd_HHmmss");
        } else
        {
            filename = RecordTitle.text + "_" + DateTime.Now.ToString("yyMMdd_HHmmss");
        }

        folderPath = Path.Combine(folderPath, filename);
        Directory.CreateDirectory(folderPath);
        
        _eItf.ExportRecord(recordsToExport, 
            folderPath, 
            streamTypes: new List<string> { "EEG", "MOTION" }, 
            "EDF"
            );
        
        _eItf.ExportRecord(recordsToExport, 
            folderPath, 
            streamTypes: new List<string> { "EEG", "MOTION", "PM", "BP" }, 
            format: "CSV", 
            version: "V2", 
            includeMarkerExtraInfos: true,
            includeDeprecatedPM: true);
    }   

    public void onInjectMarkerBtnClick()
    {
        Debug.Log("onInjectMarkerBtnClick " + MarkerValue.text + ":" + MarkerLabel.text);
        String markerValue = MarkerValue.text;
        String markerLabel = MarkerLabel.text;
        if (string.IsNullOrEmpty(markerValue)) {
            markerValue = DateTime.Now.ToString("ss");
        }
        if (string.IsNullOrEmpty(markerLabel)) {
            markerLabel = "Marker_" + markerValue;
        }
        _eItf.InjectMarker(markerLabel, markerValue);
        
    }

    public void onUpdateMarkerBtnClick()
    {
        Debug.Log("onUpdateMarkerBtnClick " + MarkerValue.text + ":" + MarkerLabel.text);
        _eItf.UpdateMarker();
    }

    void OnApplicationQuit()
    {
        Debug.Log("Application ending after " + Time.time + " seconds");
        if (_isEmotivUnityItfInitialized)
            _eItf.Stop();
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
}

