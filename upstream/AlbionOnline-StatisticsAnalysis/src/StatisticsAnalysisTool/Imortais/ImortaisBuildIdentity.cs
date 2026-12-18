namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.11";
    public const string Commit = "b243f607fca3342987245a4ef384a62f204d0457";
    public static string Display => Version + " · commit " + Commit;
}
