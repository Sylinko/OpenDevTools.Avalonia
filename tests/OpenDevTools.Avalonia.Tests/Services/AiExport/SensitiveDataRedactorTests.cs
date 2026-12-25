using System.ComponentModel;
using System.Security;
using Avalonia.Controls;
using OpenDevTools.Avalonia.Services.AiExport;

namespace OpenDevTools.Avalonia.Tests.Services.AiExport;

[TestFixture]
public class SensitiveDataRedactorTests
{
    private sealed class SampleSecretModel
    {
        [PasswordPropertyText(true)]
        public string? Pin { get; set; }

        public string? DisplayName { get; set; }
    }

    [Test]
    public void Layer1_DetectsPasswordControlAndSensitiveMembers()
    {
        AvaloniaTestFixture.RunOnUIThread(() =>
        {
            var passwordBox = new TextBox { PasswordChar = '•' };
            var child = new Border();
            var normalBox = new TextBox();

            var pinProp = typeof(SampleSecretModel).GetProperty(nameof(SampleSecretModel.Pin));
            var nameProp = typeof(SampleSecretModel).GetProperty(nameof(SampleSecretModel.DisplayName));
            using var secure = new SecureString();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(SensitiveDataRedactor.IsSensitiveControl(passwordBox), Is.True);
                Assert.That(SensitiveDataRedactor.IsSensitiveControl(normalBox), Is.False);
                Assert.That(SensitiveDataRedactor.IsSensitiveControl(child), Is.False);
                Assert.That(SensitiveDataRedactor.IsSensitiveMember(pinProp, "1234"), Is.True);
                Assert.That(SensitiveDataRedactor.IsSensitiveMember(nameProp, "Alice"), Is.False);
                Assert.That(SensitiveDataRedactor.IsSensitiveMember(nameProp, secure), Is.True);
            }
        });
    }

    [Test]
    public void Layer2_RespectsAllowlistAndScrubsSensitiveKeysUrisAndConnectionStrings()
    {
        var redactor = new SensitiveDataRedactor(AiRedactionMode.Secrets, ["TenantCustomCode"]);

        Assert.Multiple(() =>
        {
            Assert.That(redactor.IsSensitiveKey("PasswordChar"), Is.False);
            Assert.That(redactor.IsSensitiveKey("RevealPassword"), Is.False);
            Assert.That(redactor.IsSensitiveKey("TokenCount"), Is.False);
            Assert.That(redactor.IsSensitiveKey("ResourceKey"), Is.False);
            Assert.That(redactor.IsSensitiveKey("HotKey"), Is.False);

            Assert.That(redactor.IsSensitiveKey("loginPassword"), Is.True);
            Assert.That(redactor.IsSensitiveKey("api_key"), Is.True);
            Assert.That(redactor.IsSensitiveKey("TenantCustomCode"), Is.True);

            var scrubbedUri = redactor.RedactFreeText("https://user:s3cr3tPass@example.com/path?api_key=abcdef123456&page=1");
            Assert.That(scrubbedUri, Does.Not.Contain("s3cr3tPass"));
            Assert.That(scrubbedUri, Does.Not.Contain("abcdef123456"));
            Assert.That(scrubbedUri, Does.Contain("page=1"));

            var scrubbedConn = redactor.RedactFreeText("Server=db;Database=app;Password=TopSecretValue!;Encrypt=True");
            Assert.That(scrubbedConn, Does.Not.Contain("TopSecretValue!"));
            Assert.That(scrubbedConn, Does.Contain("Database=app"));
        });
    }

    [Test]
    public void Layer3And5_RedactsKnownSignaturesWithCorrelationPreservation()
    {
        var redactor = new SensitiveDataRedactor(AiRedactionMode.Secrets);
        var keyA = "sk-proj-1234567890abcdefghijklmnop";
        var keyB = "ghp_1234567890abcdefghij123456";
        var text = $"first={keyA} second={keyB} repeat={keyA}";

        var result = redactor.RedactFreeText(text);
        var jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abcDEF1234567890xyz";
        var pem = "-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA\n-----END RSA PRIVATE KEY-----";
        var auth = "Authorization: Bearer abcDEF123456.ghi789";

        Assert.Multiple(() =>
        {
            Assert.That(result, Does.Not.Contain(keyA));
            Assert.That(result, Does.Not.Contain(keyB));
            Assert.That(result, Does.Contain("<redacted:api-key#1 "));
            Assert.That(result, Does.Contain("<redacted:api-key#2 "));
            Assert.That(result.Split("<redacted:api-key#1 ").Length - 1, Is.EqualTo(2));

            Assert.That(redactor.RedactFreeText(jwt), Does.Contain("<redacted:jwt#1 "));
            Assert.That(redactor.RedactFreeText(pem), Does.Contain("<redacted:private-key#1 "));
            Assert.That(redactor.RedactFreeText(auth), Does.Contain("Bearer <redacted:token#1 "));
            Assert.That(redactor.RedactedCount, Is.GreaterThanOrEqualTo(6));
        });
    }

    [Test]
    public void Layer4_FoldsDataUrisAndSkipsSafeEntropyCandidates()
    {
        var redactor = new SensitiveDataRedactor(AiRedactionMode.Secrets);
        var dataUri = "data:image/png;base64," + new string('A', 64);
        var safeInput = "guid=550e8400-e29b-41d4-a716-446655440000 uri=avares://App/Assets/Logo.png color=#1E293B type=OpenDevTools.Avalonia.Services.AiExport.Engine svg=M0,0L10,10C20,20,30,30,40,40";
        var secretAssignment = "signingKey=A9f!k2Lm#8Qp@7Vx$3Zr";

        var folded = redactor.RedactFreeText(dataUri);
        var keptSafe = redactor.RedactFreeText(safeInput);
        var scrubbedAssign = redactor.RedactFreeText(secretAssignment);

        Assert.Multiple(() =>
        {
            Assert.That(folded, Does.StartWith("<binary:data-uri#1 image/png len="));
            Assert.That(keptSafe, Is.EqualTo(safeInput));
            Assert.That(scrubbedAssign, Does.Not.Contain("A9f!k2Lm#8Qp@7Vx$3Zr"));
            Assert.That(scrubbedAssign, Does.Contain("<redacted:secret#1 "));
        });
    }

    [Test]
    public void StrictMode_RedactsUserTextAndPiiWhileOffDisablesAllRedaction()
    {
        var strict = new SensitiveDataRedactor(AiRedactionMode.Strict);
        var off = new SensitiveDataRedactor(AiRedactionMode.Off);

        var pii = "mail=alice@example.com phone=+1-415-555-0199 valid=4111-1111-1111-1111 invalid=4111-1111-1111-1112";
        var strictPii = strict.RedactFreeText(pii);

        Assert.Multiple(() =>
        {
            Assert.That(strict.RedactUserText("Hello secret"), Is.EqualTo("<text len=12>"));
            Assert.That(strictPii, Does.Contain("<redacted:email#1 "));
            Assert.That(strictPii, Does.Contain("<redacted:phone#1 "));
            Assert.That(strictPii, Does.Contain("<redacted:card#1 "));
            Assert.That(strictPii, Does.Contain("4111-1111-1111-1112"));

            var rawSecret = "sk-proj-1234567890abcdefghijklmnop";
            Assert.That(off.RedactFreeText(rawSecret), Is.EqualTo(rawSecret));
            Assert.That(off.RedactUserText("Hello"), Is.EqualTo("Hello"));
            Assert.That(off.RedactedCount, Is.EqualTo(0));
        });
    }
}
