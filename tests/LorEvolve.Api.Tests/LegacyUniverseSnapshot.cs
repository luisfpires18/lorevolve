using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LorEvolve.Api.Data;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>Two ways to compare a universe (#688): its stored rows byte for byte, and its content without ids.</summary>
internal static partial class LegacyUniverseSnapshot
{
    /// <summary>Every row of every table, as "Table|value|value".</summary>
    public static async Task<HashSet<string>> Rows(LorEvolveApiFactory factory)
    {
        var rows = new HashSet<string>(StringComparer.Ordinal);

        await WithDb(factory, async db =>
        {
            await db.Database.OpenConnectionAsync();

            // A search index's shadow tables are its b-tree blocks, rewritten by any insert; its rows are still compared.
            const string tables = "SELECT name FROM sqlite_master WHERE type = 'table' "
                + "AND NOT (name LIKE '%SearchIndex_data' OR name LIKE '%SearchIndex_idx' OR name LIKE '%SearchIndex_docsize')";

            foreach (var table in await Read(db, tables))
            {
                rows.UnionWith((await Read(db, $"SELECT * FROM \"{table}\"")).Select(row => $"{table}|{row}"));
            }
        });

        return rows;
    }

    /// <summary>
    /// The universe's export without the universe record, ids, dates and versions, which a restore or a second seed
    /// writes anew. Arrays are sorted, because their order can follow the ids.
    /// </summary>
    public static async Task<string> Content(HttpClient client, Guid universeId)
    {
        var payload = JsonNode.Parse(DocumentText(await RawArchive(client, universeId)))!["payload"]!.AsObject();
        payload.Remove("universe");
        return Sorted(payload)!.ToJsonString();
    }

    /// <summary>
    /// Every member the file holds reads the same after a restore, text and dates included. Only ids are new, and each
    /// file id is the same new id wherever it is named.
    /// </summary>
    public static void AssertKept(JsonNode? file, JsonNode? restored, Dictionary<string, string> ids, string path)
    {
        switch (file)
        {
            case JsonObject item:
                foreach (var (key, value) in item)
                {
                    AssertKept(value, restored![key], ids, $"{path}.{key}");
                }

                break;
            case JsonArray list:
                Assert.Equal(list.Count, restored!.AsArray().Count);

                for (var index = 0; index < list.Count; index++)
                {
                    AssertKept(list[index], restored[index], ids, $"{path}[{index}]");
                }

                break;
            default:
                var expected = file?.ToJsonString() ?? "null";
                var actual = restored?.ToJsonString() ?? "null";

                if (Guid.TryParse(expected.Trim('"'), out _))
                {
                    Assert.NotEqual(expected, actual);
                    ids.TryAdd(expected, actual);
                    expected = ids[expected];
                }

                Assert.Equal($"{path}={expected}", $"{path}={actual}");
                break;
        }
    }

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject item => new JsonObject(item
            .Where(member => member.Key != "version")
            .Select(member => KeyValuePair.Create(member.Key, Sorted(member.Value)))),
        JsonArray list => new JsonArray([.. list.Select(Sorted).OrderBy(child => child?.ToJsonString(), StringComparer.Ordinal)]),
        JsonValue value when value.TryGetValue<string>(out var text) => JsonValue.Create(Volatile().Replace(text, "*")),
        _ => node?.DeepClone(),
    };

    private static async Task<List<string>> Read(LorEvolveDbContext db, string sql)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();

        while (await reader.ReadAsync())
        {
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            rows.Add(string.Join('|', values.Select(value => value is byte[] bytes ? Convert.ToHexString(bytes) : $"{value}")));
        }

        return rows;
    }

    [GeneratedRegex(@"[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}|\d{4}-\d\d-\d\dT[\d:.]+Z?")]
    private static partial Regex Volatile();
}
