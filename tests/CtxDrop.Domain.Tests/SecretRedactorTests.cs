namespace CtxDrop.Domain.Tests;

public class SecretRedactorTests
{
    [Fact]
    public void Redact_CoversKeyValueAndJsonSecrets()
    {
        var result = SecretRedactor.Redact("token=dummy-token password: 'dummy pass' {\"api_key\":\"dummy-key\"}");

        Assert.Equal("token=[REDACTED] password: '[REDACTED]' {\"api_key\":\"[REDACTED]\"}", result);
    }

    [Fact]
    public void Redact_CoversAuthorizationAndUrlCredentials()
    {
        var result = SecretRedactor.Redact("Authorization: Bearer dummy-token; {\"Authorization\":\"Bearer json-token\"}; https://user:pass@example.test/a");

        Assert.Equal("Authorization: Bearer [REDACTED]; {\"Authorization\":\"[REDACTED]\"}; https://[REDACTED]@example.test/a", result);
    }

    [Fact]
    public void Redact_CoversCommonTokenShapes()
    {
        var result = SecretRedactor.Redact("token ghp_abcdefghijklmnopqrstuvwxyz123456");

        Assert.Equal("token [REDACTED]", result);
    }

    [Theory]
    [InlineData("{\"api_key\":\"before\\\"SYNTHETIC_SUFFIX_A\"}", "{\"api_key\":\"[REDACTED]\"}")]
    [InlineData("{\"Authorization\":\"Bearer before\\\"SYNTHETIC_SUFFIX_B\"}", "{\"Authorization\":\"[REDACTED]\"}")]
    [InlineData("password='before\\'SYNTHETIC_SUFFIX_C' next=ok", "password='[REDACTED]' next=ok")]
    [InlineData("password=\"before\\\\\" next=ok", "password=\"[REDACTED]\" next=ok")]
    [InlineData("password=\"before SYNTHETIC_SUFFIX_D", "password=\"[REDACTED]\"")]
    [InlineData("{\"Authorization\":\"Bearer before SYNTHETIC_SUFFIX_E", "{\"Authorization\":\"[REDACTED]\"")]
    [InlineData("api_key=\"before SYNTHETIC_SUFFIX_F\\", "api_key=\"[REDACTED]\"")]
    [InlineData("password=\"", "password=\"[REDACTED]\"")]
    [InlineData("secret='", "secret='[REDACTED]'")]
    [InlineData("password=\"first\nsecond SYNTHETIC_SUFFIX_G\" next=ok", "password=\"[REDACTED]\" next=ok")]
    [InlineData("password=abc\"def token=another", "password=[REDACTED] token=[REDACTED]")]
    [InlineData("progress=12 code=ok", "progress=12 code=ok")]
    public void Redact_QuotedEscapesAndIncompleteValues_DoNotExposeSuffixes(string input, string expected)
    {
        Assert.Equal(expected, SecretRedactor.Redact(input));
        Assert.Equal(expected, JobFailure.FromException(new ToolException(input)).Message);
        Assert.Equal(expected, JobFailure.FromException(new IOException(input)).Message);
    }
}
