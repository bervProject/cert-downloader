using System.Globalization;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class UpdatePayloadPropertyTests
{
    private static readonly Gen<string> Text =
        Gen.Elements("abcdefghijklmnopqrstuvwxyz0123456789 ".ToCharArray())
            .ArrayOf()
            .Where(a => a.Length > 0)
            .Select(a => new string(a));

    private static readonly Gen<DateOnly> Date =
        Gen.Choose(0, 20000).Select(d => new DateOnly(2000, 1, 1).AddDays(d));

    private static Gen<T?> OptionalRef<T>(Gen<T> inner) where T : class =>
        Gen.OneOf(Gen.Constant<T?>(null), inner.Select(v => (T?)v));

    private static Gen<DateOnly?> OptionalDate() =>
        Gen.OneOf(Gen.Constant<DateOnly?>(null), Date.Select(d => (DateOnly?)d));

    // Remote value: absent, equal to the entry value, or an independent value.
    private static Gen<T?> RemoteValue<T>(T? entryValue, Gen<T?> independent) where T : struct =>
        entryValue is { } v
            ? Gen.OneOf(Gen.Constant<T?>(null), Gen.Constant<T?>(v), independent)
            : independent;

    private static Gen<string?> RemoteLink(string? entryValue, Gen<string?> independent) =>
        entryValue is { } v
            ? Gen.OneOf(Gen.Constant<string?>(null), Gen.Constant<string?>(v), independent)
            : independent;

    // Feature: supabase-migration, Property 4: Update payload never clears a value
    // Validates: Requirements 5.2, 5.3
    [Property(MaxTest = 100)]
    public Property UpdatePayloadNeverClearsAValue()
    {
        var gen =
            from title in Text
            from link in OptionalRef(Text)
            from start in OptionalDate()
            from expiration in OptionalDate()
            from remoteLink in RemoteLink(link, OptionalRef(Text))
            from remoteStart in RemoteValue(start, OptionalDate())
            from remoteExpiration in RemoteValue(expiration, OptionalDate())
            from hasRemote in Gen.Elements(true, true, true, false)
            select (
                Entry: new ManifestEntry("cert", title, "p.pdf", "sha", link, DateTimeOffset.UnixEpoch, start, expiration),
                Remote: hasRemote
                    ? new RemoteRecord("id-1", "Azure:cert", "old name", remoteLink, remoteStart, remoteExpiration)
                    : null);

        return Prop.ForAll(gen.ToArbitrary(), t =>
        {
            var (entry, remote) = t;
            var payload = RecordMapper.ToUpdatePayload(entry, remote);

            var nameOk = payload["name"]?.GetValue<string>() == entry.Title;

            var linkOk = entry.ShareLink is { } l && l != remote?.Link
                ? payload["link"]?.GetValue<string>() == l
                : !payload.ContainsKey("link");

            var startOk = DateOk(payload, "achieved_date", entry.StartDate, remote?.AchievedDate);
            var expirationOk = DateOk(payload, "expiration", entry.ExpirationDate, remote?.Expiration);

            var noNulls = payload.All(kv => kv.Value is not null);

            return nameOk && linkOk && startOk && expirationOk && noNulls;
        });
    }

    private static bool DateOk(System.Text.Json.Nodes.JsonObject payload, string key, DateOnly? entryValue, DateOnly? remoteValue)
    {
        if (entryValue is { } v && v != remoteValue)
        {
            return payload[key]?.GetValue<string>() == v.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        return !payload.ContainsKey(key);
    }
}
