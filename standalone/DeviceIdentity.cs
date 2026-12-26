using System;
using System.Security.Cryptography;

internal static class DeviceIdentity
{
    private const string KeyName = "EclipseIsland.Beta.Device.v1";
    public static string GetFingerprint()
    {
        using var key = OpenOrCreate();
        using var rsa = new RSACng(key);
        return Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()));
    }
    public static byte[] SignChallenge(byte[] challenge)
    {
        if (challenge == null || challenge.Length != 32) throw new ArgumentException("Expected a 32-byte server challenge.");
        using var key = OpenOrCreate();
        using var rsa = new RSACng(key);
        return rsa.SignData(challenge, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }
    public static byte[] ExportPublicKey()
    {
        using var key = OpenOrCreate();
        using var rsa = new RSACng(key);
        return rsa.ExportSubjectPublicKeyInfo();
    }
    private static CngKey OpenOrCreate()
    {
        var provider = new CngProvider("Microsoft Platform Crypto Provider");
        if (CngKey.Exists(KeyName, provider)) return CngKey.Open(KeyName, provider);
        var parameters = new CngKeyCreationParameters
        {
            Provider = provider,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing
        };
        parameters.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
        return CngKey.Create(CngAlgorithm.Rsa, KeyName, parameters);
    }
}
