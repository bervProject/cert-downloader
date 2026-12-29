using System.Text.Json.Nodes;
using CertDownloader.Sync;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class RowMappingRoundTripProperties
{
    // Feature: supabase-migration, Property 5: Row mapping round trip
    // **Validates: Requirements 4.2**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CreatePayloadGenerators) })]
    public bool RowBuiltFromCreatePayload_ParsesBackToTheEntry(CreatePayloadScenario s, Guid id, bool explicitNulls)
    {
        var e = s.Entry;
        JsonObject row = RecordMapper.ToCreatePayload(s.Provider, e);
        row["id"] = id.ToString();

        if (explicitNulls)
        {
            // PostgREST returns absent optional values as JSON null; both forms must read as no value.
            foreach (var column in new[] { "link", "achieved_date", "expiration" })
            {
                if (!row.ContainsKey(column))
                {
                    row[column] = null;
                }
            }
        }

        var record = RecordMapper.FromJson(row);

        return record.Id == id.ToString()
            && record.SyncKey == $"{SourceMap.For(s.Provider)}:{SyncKey.SourceId(e)}"
            && record.Name == e.Title
            && record.Link == e.ShareLink
            && record.AchievedDate == e.StartDate
            && record.Expiration == e.ExpirationDate;
    }
}
