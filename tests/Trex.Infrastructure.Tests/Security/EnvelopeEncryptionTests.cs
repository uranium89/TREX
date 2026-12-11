using System.Text;

using Trex.Application.Security;

namespace Trex.Infrastructure.Tests.Security;

public sealed class EnvelopeEncryptionTests
{
    private static string Key(byte value) => Convert.ToBase64String(Enumerable.Repeat(value, 32).ToArray());

    [Fact]
    public async Task Encrypts_with_a_data_key_and_decrypts()
    {
        var provider = new AesKekWrappingKeyProvider(
            new Dictionary<string, string> { ["k1"] = Key(1) }, "k1");
        var service = new EnvelopeEncryptionService(provider);
        var plaintext = Encoding.UTF8.GetBytes("sensitive secret value");

        var envelope = await service.EncryptAsync(plaintext, "tenant-a|secret");
        var decrypted = await service.DecryptAsync(envelope, "tenant-a|secret");

        Assert.Equal("k1", envelope.KeyId);
        Assert.Equal("AES-256-GCM", envelope.PayloadAlgorithm);
        Assert.Equal(plaintext, decrypted);
        Assert.NotEqual(plaintext, envelope.Ciphertext);
    }

    [Fact]
    public async Task Rotation_keeps_old_envelopes_decryptable_and_uses_the_active_key()
    {
        var keys = new Dictionary<string, string> { ["k1"] = Key(1), ["k2"] = Key(2) };
        var oldService = new EnvelopeEncryptionService(
            new AesKekWrappingKeyProvider(keys, "k1"));
        var envelope = await oldService.EncryptAsync(
            Encoding.UTF8.GetBytes("value"), "tenant-a|secret");

        var rotatedService = new EnvelopeEncryptionService(
            new AesKekWrappingKeyProvider(keys, "k2"));
        var newEnvelope = await rotatedService.EncryptAsync(
            Encoding.UTF8.GetBytes("value"), "tenant-a|secret");

        Assert.Equal("k1", envelope.KeyId);
        Assert.Equal("k2", newEnvelope.KeyId);
        Assert.Equal(
            "value",
            Encoding.UTF8.GetString(await rotatedService.DecryptAsync(envelope, "tenant-a|secret")));
        Assert.Equal(
            "value",
            Encoding.UTF8.GetString(await rotatedService.DecryptAsync(newEnvelope, "tenant-a|secret")));
    }

    [Fact]
    public async Task Wrong_associated_data_or_missing_key_fails_closed()
    {
        var provider = new AesKekWrappingKeyProvider(
            new Dictionary<string, string> { ["k1"] = Key(1) }, "k1");
        var service = new EnvelopeEncryptionService(provider);
        var envelope = await service.EncryptAsync(Encoding.UTF8.GetBytes("value"), "aad-1");

        await Assert.ThrowsAsync<EnvelopeEncryptionException>(
            () => service.DecryptAsync(envelope, "aad-2"));

        var missing = new EnvelopeEncryptionService(
            new AesKekWrappingKeyProvider(new Dictionary<string, string> { ["k2"] = Key(2) }, "k2"));
        await Assert.ThrowsAsync<EnvelopeEncryptionException>(
            () => missing.DecryptAsync(envelope, "aad-1"));
    }

    [Fact]
    public void Invalid_key_material_is_rejected()
    {
        Assert.Throws<EnvelopeEncryptionException>(() => new AesKekWrappingKeyProvider(
            new Dictionary<string, string> { ["k1"] = "not-base64" }, "k1"));
        Assert.Throws<EnvelopeEncryptionException>(() => new AesKekWrappingKeyProvider(
            new Dictionary<string, string> { ["k1"] = Convert.ToBase64String(new byte[16]) }, "k1"));
        Assert.Throws<EnvelopeEncryptionException>(() => new AesKekWrappingKeyProvider(
            new Dictionary<string, string> { ["k1"] = Key(1) }, "missing"));
    }
}