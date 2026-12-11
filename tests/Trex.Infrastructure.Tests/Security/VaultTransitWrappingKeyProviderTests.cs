using System.Net;
using System.Text;

using Trex.Application.Security;
using Trex.Infrastructure.Security;

namespace Trex.Infrastructure.Tests.Security;

public sealed class VaultTransitWrappingKeyProviderTests
{
    [Fact]
    public async Task Wrap_and_unwrap_use_vault_transit_without_exposing_the_token()
    {
        var dataKey = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        var handler = new StubHandler(request =>
        {
            Assert.Equal("token-value", request.Headers.GetValues("X-Vault-Token").Single());
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/encrypt/trex-envelope", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, """{"data":{"ciphertext":"vault:v1:abc"}}""");
            }

            return Json(
                HttpStatusCode.OK,
                "{\"data\":{\"plaintext\":\"" + Convert.ToBase64String(dataKey) + "\"}}");
        });
        var provider = new VaultTransitWrappingKeyProvider(
            new HttpClient(handler),
            new VaultTransitOptions
            {
                BaseAddress = "http://vault.test",
                Token = "token-value",
                KeyId = "vault-v1"
            });

        var wrapped = await provider.WrapAsync(dataKey, "tenant-a|name");
        var unwrapped = await provider.UnwrapAsync(wrapped, "tenant-a|name");

        Assert.Equal("vault-v1", wrapped.KeyId);
        Assert.Equal("vault-transit", wrapped.Algorithm);
        Assert.Equal("vault:v1:abc", Encoding.UTF8.GetString(wrapped.Ciphertext));
        Assert.Equal(dataKey, unwrapped);
        Assert.DoesNotContain("token-value", wrapped.Ciphertext.Select(value => (char)value).ToString()!);
    }

    [Fact]
    public async Task A_kms_failure_is_explicit_and_does_not_leak_the_response()
    {
        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("internal kms detail")
        }));
        var provider = new VaultTransitWrappingKeyProvider(
            new HttpClient(handler),
            new VaultTransitOptions { BaseAddress = "http://vault.test", Token = "token" });

        var exception = await Assert.ThrowsAsync<EnvelopeEncryptionException>(
            () => provider.WrapAsync(new byte[32], "aad"));
        Assert.DoesNotContain("internal kms detail", exception.Message, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> Json(HttpStatusCode code, string body) =>
        Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });

    private sealed class StubHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request);
    }
}