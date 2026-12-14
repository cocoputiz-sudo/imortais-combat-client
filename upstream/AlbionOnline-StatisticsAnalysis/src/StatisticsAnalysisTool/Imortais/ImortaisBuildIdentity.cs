namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.6";
    public const string Commit = "cbcf1bed0f009404d747ca11664c4173e7088308";
    public static string Display => Version + " · commit " + Commit;
}
