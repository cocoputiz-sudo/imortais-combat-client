namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.10";
    public const string Commit = "996a96edd72392b46c8449d8e1437021a9d6f52a";
    public static string Display => Version + " · commit " + Commit;
}
