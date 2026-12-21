namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.12";
    public const string Commit = "ad78ebfd18576c4337a80127d11abf37e6e9138f";
    public static string Display => Version + " · commit " + Commit;
}
