using System.Net;
using System.Security.Cryptography;
using System.Text;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Options;
using Feedarr.Api.Services.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Feedarr.Api.Tests;

public sealed class Net10SecurityCompatibilityTests
{
    [Theory]
    [InlineData("10.2.3.40/ +24 ", "10.2.3.255", true)]
    [InlineData("10.2.3.40/24", "10.2.4.1", false)]
    [InlineData("10.2.3.40/24", "::ffff:10.2.3.2", true)]
    [InlineData("2001:db8:0:1::12/65", "2001:db8:0:1::a", true)]
    [InlineData("2001:db8:0:1::12/65", "2001:db8:0:1:8000::a", false)]
    [InlineData("::ffff:10.2.3.40/120", "::ffff:10.2.3.255", true)]
    [InlineData("::ffff:10.2.3.40/120", "::ffff:10.2.4.1", false)]
    [InlineData("::ffff:10.2.3.40/120", "10.2.3.2", false)]
    [InlineData("::ffff:10.2.3.40/96", "::ffff:192.0.2.1", true)]
    [InlineData("::/64", "::ffff:192.0.2.1", true)]
    [InlineData("::1/128", "::ffff:0.0.0.1", false)]
    [InlineData("2001:db8::/32", "::ffff:192.0.2.1", false)]
    [InlineData(null, "127.0.0.1", false)]
    public async Task ConfiguredCidrPreservesLegacyTrustAndConsumesOnlyOneHop(string? cidr, string remote, bool trusted)
    {
        using var services = new ServiceCollection().AddLogging()
            .Configure<ForwardedHeadersOptions>(options =>
                ForwardedHeaderTrust.Configure(options, new() { KnownNetworks = cidr is null ? [] : [cidr] }))
            .BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        ForwardedHeaderTrust.Use(app);
        app.Run(_ => Task.CompletedTask);

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        context.Request.Scheme = "http";
        context.Request.Host = new("internal:8080");
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.1, 198.51.100.2";
        context.Request.Headers["X-Forwarded-Proto"] = "http, https";
        context.Request.Headers["X-Forwarded-Host"] = "untrusted.test, feedarr.test";

        await app.Build()(context);

        Assert.Equal(trusted ? "https" : "http", context.Request.Scheme);
        Assert.Equal(trusted ? "feedarr.test" : "internal:8080", context.Request.Host.Value);
        Assert.Equal(trusted ? IPAddress.Parse("198.51.100.2") : IPAddress.Parse(remote), context.Connection.RemoteIpAddress);
        Assert.Equal(trusted ? "203.0.113.1" : "203.0.113.1, 198.51.100.2", context.Request.Headers["X-Forwarded-For"].ToString());
    }

    [Theory]
    [InlineData("10.2.3.40/33")]
    [InlineData("2001:db8::/129")]
    [InlineData("10.2.3.40/-1")]
    [InlineData("10.2.3.40")]
    [InlineData("feedarr.test/24")]
    public void InvalidCidrStillFailsClosed(string cidr)
    {
        var failure = Assert.Throws<InvalidOperationException>(() =>
            ForwardedHeaderTrust.Configure(new(), new BasicAuthTransportSecurityOptions { KnownNetworks = [cidr] }));
        Assert.Contains("Security:KnownNetworks", failure.Message);
    }

    [Theory]
    [InlineData("Équipe-🔑-2026!", "q1RQWVjS5QInBDnpi8unnyxXoK4zumYJBi5cz9zKdqI=")]
    [InlineData("FixtureLegacy-2026!", "8zVYkTIib/wrjA8sCcZcJmkpFnjpyRvvL5YvXk8dB5ZHydYVmJJ36HE1yeDnoFOn")]
    public void LegacyPasswordHashesRemainValid(string password, string hash)
    {
        var settings = new SecuritySettings { Username = "fixture", PasswordHash = hash, PasswordSalt = "AAECAwQFBgcICQoLDA0ODw==" };
        Assert.True(CredentialValidator.Validate("fixture", password, settings));
        Assert.False(CredentialValidator.Validate("fixture", password + "x", settings));
        Assert.False(CredentialValidator.Validate("other", password, settings));
    }

    [Fact]
    public void PasswordHashKeepsLegacyEncodingAndStoredLengths()
    {
        const string password = "Example\ud800ended";
        var settings = new SecuritySettings
        {
            Username = "fixture",
            PasswordHash = "qUmbUsy6lJJ1Me1G3iWYcRqWysPaGL/JfYNi71jaAc4=",
            PasswordSalt = "AAECAwQFBgcICQoLDA0ODw=="
        };
        Assert.True(CredentialValidator.Validate("fixture", password, settings));

        var (hash, salt) = CredentialValidator.HashPassword(password);
        var saltBytes = Convert.FromBase64String(salt);
        Assert.Equal(16, saltBytes.Length);
        Assert.Equal(32, Convert.FromBase64String(hash).Length);
        var expected = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), saltBytes, 100_000, HashAlgorithmName.SHA256, 32);
        Assert.Equal(Convert.ToBase64String(expected), hash);
    }
}
