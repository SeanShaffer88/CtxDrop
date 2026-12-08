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
}
