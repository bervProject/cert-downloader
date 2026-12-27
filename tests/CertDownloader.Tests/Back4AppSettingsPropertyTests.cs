using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class Back4AppSettingsPropertyTests
{
    private static readonly string?[] BlankValues = [null, "", " ", "   ", "\t", "\r\n", " \t "];

    private static readonly string[] InvalidUrls =
    [
        "http://parseapi.back4app.com", "ftp://example.com", "/relative/path", "not a url",
        "parseapi.back4app.com", "HTTP://example.com/parse", "file:///c:/temp",
    ];

    private static readonly Gen<string> Token =
        Gen.Elements("abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH".ToCharArray())
            .ArrayOf()
            .Where(a => a.Length > 0)
            .Select(a => new string(a));

    private static Func<string, string?> Env(Dictionary<string, string?> vars) =>
        name => vars.TryGetValue(name, out var v) ? v : null;

    // Feature: back4app-manifest-sync, Property 3: Settings validation rejects invalid input
    // Validates: Requirements 2.3, 2.4, 2.5, 2.6, 2.7, 2.8
    [Property(MaxTest = 100)]
    public Property BlankOrInvalidInputThrows()
    {
        var gen =
            from badKind in Gen.Choose(0, 2) // 0: app id, 1: api key, 2: url
            from blankIdx in Gen.Choose(0, BlankValues.Length - 1)
            from urlIdx in Gen.Choose(0, InvalidUrls.Length - 1)
            from appId in Token
            from apiKey in Token
            from className in Token
            select (badKind, blankIdx, urlIdx, appId, apiKey, className);

        return Prop.ForAll(gen.ToArbitrary(), t =>
        {
            var vars = new Dictionary<string, string?>
            {
                [Back4AppSettings.AppIdVariable] = t.badKind == 0 ? BlankValues[t.blankIdx] : t.appId,
                [Back4AppSettings.RestApiKeyVariable] = t.badKind == 1 ? BlankValues[t.blankIdx] : t.apiKey,
                [Back4AppSettings.ServerUrlVariable] = t.badKind == 2 ? InvalidUrls[t.urlIdx] : null,
                [Back4AppSettings.ClassNameVariable] = t.className,
            };

            var ex = Record.Exception(() => Back4AppSettings.FromEnvironment(Env(vars)));
            return (ex is SyncConfigurationException).ToProperty();
        });
    }

    // Feature: back4app-manifest-sync, Property 3: Settings validation rejects invalid input
    // Validates: Requirements 2.3, 2.4, 2.5, 2.6
    [Property(MaxTest = 100)]
    public Property ValidInputReturnsSuppliedValuesOrDefaults()
    {
        var gen =
            from appId in Token
            from apiKey in Token
            from host in Token
            from className in Token
            from useUrl in Gen.Elements(true, false)
            from useClass in Gen.Elements(true, false)
            select (appId, apiKey, host, className, useUrl, useClass);

        return Prop.ForAll(gen.ToArbitrary(), t =>
        {
            var url = $"https://{t.host.ToLowerInvariant()}.example.com";
            var vars = new Dictionary<string, string?>
            {
                [Back4AppSettings.AppIdVariable] = t.appId,
                [Back4AppSettings.RestApiKeyVariable] = t.apiKey,
                [Back4AppSettings.ServerUrlVariable] = t.useUrl ? url : null,
                [Back4AppSettings.ClassNameVariable] = t.useClass ? t.className : null,
            };

            var s = Back4AppSettings.FromEnvironment(Env(vars));

            var expectedUrl = new Uri(t.useUrl ? url : Back4AppSettings.DefaultServerUrl);
            var expectedClass = t.useClass ? t.className : Back4AppSettings.DefaultClassName;

            return (s.AppId == t.appId
                    && s.RestApiKey == t.apiKey
                    && s.ServerUrl == expectedUrl
                    && s.ClassName == expectedClass).ToProperty();
        });
    }
}
