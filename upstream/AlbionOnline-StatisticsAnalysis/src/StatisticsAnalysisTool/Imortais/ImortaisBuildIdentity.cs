namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.9";
    public const string Commit = "ff321c150c97a9c7e050644323cd9fe1a24d95bb";
    public static string Display => Version + " · commit " + Commit;
}
