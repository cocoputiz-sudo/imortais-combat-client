namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.14";
    public const string Commit = "c82fb228f17b2fc7c1441bfd1ab97e30806b9275";
    public static string Display => Version + " · commit " + Commit;
}
