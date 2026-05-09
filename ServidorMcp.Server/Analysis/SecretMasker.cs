using System.Text.RegularExpressions;

namespace ServidorMcp.Server.Analysis;

internal static partial class SecretMasker
{
    private const string Mask = "***";

    private static readonly string[] SensitiveKeys =
    [
        "password", "pwd", "secret", "token", "apikey", "api_key", "key", "clientsecret"
    ];

    public static string MaskSecrets(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return input;

        var masked = input;

        // Connection string patterns: Password=..., Pwd=...
        masked = ConnectionStringKeyValueRegex().Replace(masked, m =>
        {
            var key = m.Groups["key"].Value;
            if (IsSensitiveKey(key))
                return $"{key}={Mask}";

            return m.Value;
        });

        // JSON-like: "password": "..." or password: ...
        masked = JsonKeyValueRegex().Replace(masked, m =>
        {
            var key = m.Groups["key"].Value;
            if (IsSensitiveKey(key))
                return m.Groups["prefix"].Value + Mask + m.Groups["suffix"].Value;

            return m.Value;
        });

        return masked;
    }

    private static bool IsSensitiveKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        foreach (var s in SensitiveKeys)
        {
            if (key.Contains(s, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    [GeneratedRegex(@"(?<key>[A-Za-z_][A-Za-z0-9_\-]*)\s*=\s*(?<value>[^;\r\n]+)", RegexOptions.Compiled)]
    private static partial Regex ConnectionStringKeyValueRegex();

    [GeneratedRegex("(?<prefix>(\"|')?(?<key>[A-Za-z_][A-Za-z0-9_\\-]*)\"?\\s*[:=]\\s*\"?)(?<value>[^\"\\r\\n,}]+)(?<suffix>\"?)", RegexOptions.Compiled)]
    private static partial Regex JsonKeyValueRegex();
}
