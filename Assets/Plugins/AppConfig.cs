/// <summary>
/// Contain configuration of a specific App.
/// </summary>
public static class AppConfig
{
    public static string AppVersion          = "1.1.0";
    public static string AppName             = "emotiv-recorder-unity";
    public static string ClientId            = "BP1ieakSH61r2qwgmV4hRcFLUkykwzUUPqWECAI1";
    public static string ClientSecret        = "m13eNPCTtECXvc2ncP8ydWQ7Wy5GrzVFQzD0RYsEOxKapgUZ4cR7Te7AxVojrBlMInp5gmPwNrNUz94CBHBwUS49Hh0lxHH3JVgkJqPVlfWPZZYX0GiIHcSbQWL1H7cd";
    public static bool IsDataBufferUsing     = false; // Set false if you want to display data directly to MessageLog without storing in Data Buffer
    public static bool AllowSaveLogToFile    = true; // Set true to save log to file and cortex token to local file for next time use
    
    #if !USE_EMBEDDED_LIB && !UNITY_ANDROID && !UNITY_IOS
    // only for desktop without embedded cortex
    public static string AppUrl              = "wss://localhost:6868"; // for desktop without embedded cortex
    #else
    public static string AppUrl              = ""; // Don't need AppUrl for mobile and embedded cortex
    #endif

}