using System.Globalization;
using Amazon.DynamoDBv2.DataModel;
using Amazon.DynamoDBv2.DocumentModel;

namespace GetTrainMate.Api.Models;

/// <summary>
/// Parses ISO-8601 CreatedAt values written by hand or by older admin tools
/// (e.g. "2026-12-04T16:30:00Z" without fractional seconds). The default
/// DynamoDB DateTime converter rejects those and 500s any path that loads the row.
/// </summary>
public sealed class FlexibleIsoDateTimeConverter : IPropertyConverter
{
    static readonly string[] Formats =
    {
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "o",
    };

    public DynamoDBEntry ToEntry(object value)
    {
        var dt = value is DateTime d ? d : default;
        if (dt == default)
            return new Primitive(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        return new Primitive(dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
    }

    public object FromEntry(DynamoDBEntry entry)
    {
        if (entry == null || entry is DynamoDBNull)
            return default(DateTime);

        if (entry is Primitive prim)
        {
            if (prim.Type == DynamoDBEntryType.Numeric
                && double.TryParse(prim.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var epoch))
            {
                // DynamoDB SDK sometimes stores DateTime as epoch seconds/ms.
                if (epoch > 1_000_000_000_000d) // ms
                    return DateTimeOffset.FromUnixTimeMilliseconds((long)epoch).UtcDateTime;
                if (epoch > 1_000_000_000d) // seconds
                    return DateTimeOffset.FromUnixTimeSeconds((long)epoch).UtcDateTime;
            }

            var raw = prim.AsString();
            if (string.IsNullOrWhiteSpace(raw))
                return default(DateTime);

            if (DateTime.TryParseExact(
                    raw,
                    Formats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var exact))
                return exact;

            if (DateTime.TryParse(
                    raw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsed))
                return parsed;
        }

        throw new InvalidOperationException(
            $"Unable to convert [{entry}] to System.DateTime with FlexibleIsoDateTimeConverter.");
    }
}
