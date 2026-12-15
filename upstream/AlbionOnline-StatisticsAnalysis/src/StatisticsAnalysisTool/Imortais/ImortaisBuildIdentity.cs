namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.7";
    public const string Commit = "6c57e9db37101bff8e376018299c2d262e67a5f5";
    public static string Display => Version + " · commit " + Commit;
}
