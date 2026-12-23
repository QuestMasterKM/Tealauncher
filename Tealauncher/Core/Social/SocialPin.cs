using System.Globalization;

namespace Tealauncher.Core.Social;

public static class SocialPin
{
    const string MainServer = "https://51.77.53.215:5664";
    const string RussianServer = "https://153.80.22.38";

    public static readonly string[] Servers = InRussia() ? [RussianServer, MainServer] : [MainServer, RussianServer];

    public const string SkinsHash = "A49CF9E28931CED7DB7A25BF57413B86ADFFC58FFE41AE188B83C3BBD9B0A567";

    public const string SkinsCertDer = "MIIBXDCCAQGgAwIBAgIJAOGrh2dHXNSTMAoGCCqGSM49BAMCMBYxFDASBgNVBAMTC1RlYWxhdW5jaGVyMCAXDTI2MTEwNTE3NDExNFoYDzIwNTYxMTA2MTc0MTE0WjAWMRQwEgYDVQQDEwtUZWFsYXVuY2hlcjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABHrIwdBXy09WJOgdL3Jt8ctqiwAs8Z66ogerDCa0MNw3ejbh9zLc4JIiFKe2GCZKzRNnTqbRNXyIAz9oV3PMNRCjNjA0MAwGA1UdEwEB/wQCMAAwDwYDVR0RBAgwBocEM0011zATBgNVHSUEDDAKBggrBgEFBQcDATAKBggqhkjOPQQDAgNJADBGAiEA3I44ILDFJUpE3tw9RGqUMzWBZwtQfEdhh+xwegnQ29ECIQDwaXGYs6AhU1ZgWShO7bekHYMPdzOkwjgImkO64oveVA==";

    public const string RussianHash = "91A980BBBF65CA236D40CD05C096286E6E9C4C797F780615E47EE580C616DA90";

    public const string RussianCertDer = "MIIBWzCCAQCgAwIBAgIIKm8o8/m/4aQwCgYIKoZIzj0EAwIwFjEUMBIGA1UEAxMLVGVhbGF1bmNoZXIwIBcNMjYxMjIyMTYzNDQ2WhgPMjA1NjEyMjMxNjM0NDZaMBYxFDASBgNVBAMTC1RlYWxhdW5jaGVyMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE/6VICjRHlGriieAsSdHoC40fgR7RYugAhtNiY/ZK5NFddI0bi12DhmOkjX2MZHbGGxS4lGgzIpQHd8myP09xj6M2MDQwDAYDVR0TAQH/BAIwADAPBgNVHREECDAGhwSZUBYmMBMGA1UdJQQMMAoGCCsGAQUFBwMBMAoGCCqGSM49BAMCA0kAMEYCIQDGw6ujSvB+lgRC5IjYA5WBSHISTYWtQQboflrjbu7WKgIhAPqP8Hj1UH7sto7epOoJoqVAyvPwPP474JbYKawxyfq4";

    public static readonly string[] Hashes = ["428DDC2520B544960DD2F89F6803F203AFEB315D386E7380D245BCDB2FD6B071", SkinsHash, RussianHash];

    static bool InRussia()
    {
        try
        {
            return RegionInfo.CurrentRegion.TwoLetterISORegionName == "RU";
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
