namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.13";
    public const string Commit = "2be332d9eed0b2a423f217124093c5bbf98de04c";
    public static string Display => Version + " · commit " + Commit;
}
