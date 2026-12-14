namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.5";
    public const string Commit = "83dab73f1b9b01f9f938ed828872e363097bda71";
    public static string Display => Version + " · commit " + Commit;
}
