using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class SupabaseSettingsPropertyTests
{
    private static readonly string?[] BlankValues = [null, "", " ", "   ", "\t", "\r\n", " \t "];

    private static readonly string[] InvalidUrls =
    [
        "http://abc.supabase.co", "ftp://example.com", "/relative/path", "not a url",
        "abc.supabase.co", "HTTP://example.com", "file:///c:/temp",
    ];

    private static readonly string[] InvalidTables = ["1abc", "a-b", "a b", "a/b", "a?x=1", "a.b", new string('a', 64)];

    private static readonly Gen<string> Token =
        Gen.Elements("abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH".ToCharArray())
            .ArrayOf()
            .Where(a => a.Length > 0)
            .Select(a => new string(a));

    private static Func<string, string?> Env(Dictionary<string, string?> vars) =>
        name => vars.TryGetValue(name, out var v) ? v : null;

    // Feature: supabase-migration, Property 1: Write-settings validation
    // Validates: Requirements 1.2, 1.3, 1.4, 1.5, 1.6
    [Property(MaxTest = 100)]
    public Property BlankOrInvalidInputThrows()
    {
        var gen =
            from badKind in Gen.Choose(0, 2) // 0: url, 1: key, 2: table
            from blankIdx in Gen.Choose(0, BlankValues.Length - 1)
            from urlIdx in Gen.Choose(0, InvalidUrls.Length - 1)
            from tableIdx in Gen.Choose(0, InvalidTables.Length - 1)
            from host in Token
            from key in Token
            select (badKind, blankIdx, urlIdx, tableIdx, host, key);

        return Prop.ForAll(gen.ToArbitrary(), t =>
        {
            var vars = new Dictionary<string, string?>
            {
                [SupabaseSettings.UrlVariable] = t.badKind == 0
                    ? (t.blankIdx % 2 == 0 ? BlankValues[t.blankIdx] : InvalidUrls[t.urlIdx])
                    : $"https://{t.host.ToLowerInvariant()}.supabase.co",
                [SupabaseSettings.SecretKeyVariable] = t.badKind == 1 ? BlankValues[t.blankIdx] : t.key,
                [SupabaseSettings.TableVariable] = t.badKind == 2 ? InvalidTables[t.tableIdx] : null,
            };
            var ex = Record.Exception(() => SupabaseSettings.FromEnvironment(Env(vars)));
            return (ex is SyncConfigurationException).ToProperty();
        });
    }

    // Feature: supabase-migration, Property 1: Write-settings validation
    // Validates: Requirements 1.2, 1.3, 1.4, 1.5, 1.6
    [Property(MaxTest = 100)]
    public Property ValidInputReturnsSuppliedValuesOrDefaults()
    {
        var gen =
            from key in Token
            from host in Token
            from table in Token
            from mode in Gen.Choose(0, 2) // 0: valid table, 1: unset, 2: blank
            from blankIdx in Gen.Choose(0, BlankValues.Length - 1)
            select (key, host, table, mode, blankIdx);

        return Prop.ForAll(gen.ToArbitrary(), t =>
        {
            var url = $"https://{t.host.ToLowerInvariant()}.supabase.co";
            var tableName = ("t" + t.table)[..Math.Min(63, t.table.Length + 1)];
            var vars = new Dictionary<string, string?>
            {
                [SupabaseSettings.UrlVariable] = url,
                [SupabaseSettings.SecretKeyVariable] = t.key,
                [SupabaseSettings.TableVariable] = t.mode switch
                {
                    0 => tableName,
                    1 => null,
                    _ => BlankValues[t.blankIdx],
                },
            };
            var s = SupabaseSettings.FromEnvironment(Env(vars));
            var expectedTable = t.mode == 0 ? tableName : SupabaseSettings.DefaultTable;
            return (s.ApiKey == t.key
                    && s.Url == new Uri(url)
                    && s.Table == expectedTable).ToProperty();
        });
    }

    // Feature: supabase-migration, Property 2: Read-only settings never carry the secret key
    // Validates: Requirements 2.1, 2.2, 2.3
    [Property(MaxTest = 100)]
    public Property ReadOnlyUsesPublishableKeyWhateverSecretHolds()
    {
        var gen =
            from publishable in Token
            from secretToken in Token
            from secretBlankIdx in Gen.Choose(0, BlankValues.Length - 1)
            from secretKind in Gen.Choose(0, 2) // 0: token, 1: blank/unset, 2: same as publishable
            from host in Token
            select (publishable, secret: secretKind == 0 ? secretToken : secretKind == 1 ? BlankValues[secretBlankIdx] : publishable, host);

        return Prop.ForAll(gen.ToArbitrary(), t =>
        {
            var vars = new Dictionary<string, string?>
            {
                [SupabaseSettings.UrlVariable] = $"https://{t.host.ToLowerInvariant()}.supabase.co",
                [SupabaseSettings.PublishableKeyVariable] = t.publishable,
                [SupabaseSettings.SecretKeyVariable] = t.secret,
            };
            return (SupabaseSettings.FromEnvironmentReadOnly(Env(vars)).ApiKey == t.publishable).ToProperty();
        });
    }

    // Feature: supabase-migration, Property 2: Read-only settings never carry the secret key
    // Validates: Requirements 2.1, 2.2, 2.3
    [Property(MaxTest = 100)]
    public Property ReadOnlyThrowsWhenUrlOrPublishableKeyInvalid()
    {
        var gen =
            from badUrl in Gen.Elements(true, false)
            from blankIdx in Gen.Choose(0, BlankValues.Length - 1)
            from urlIdx in Gen.Choose(0, InvalidUrls.Length - 1)
            from useBlankUrl in Gen.Elements(true, false)
            from host in Token
            from key in Token
            from secret in Token
            select (badUrl, blankIdx, urlIdx, useBlankUrl, host, key, secret);

        return Prop.ForAll(gen.ToArbitrary(), t =>
        {
            var vars = new Dictionary<string, string?>
            {
                [SupabaseSettings.UrlVariable] = t.badUrl
                    ? (t.useBlankUrl ? BlankValues[t.blankIdx] : InvalidUrls[t.urlIdx])
                    : $"https://{t.host.ToLowerInvariant()}.supabase.co",
                [SupabaseSettings.PublishableKeyVariable] = t.badUrl ? t.key : BlankValues[t.blankIdx],
                [SupabaseSettings.SecretKeyVariable] = t.secret, // valid secret must not rescue invalid input
            };
            var ex = Record.Exception(() => SupabaseSettings.FromEnvironmentReadOnly(Env(vars)));
            return (ex is SyncConfigurationException).ToProperty();
        });
    }
}
