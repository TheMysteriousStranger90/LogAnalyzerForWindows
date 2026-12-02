using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace LogAnalyzerForWindows.Models.Reader;

/// <summary>
/// Extracts the event-specific fields (EventData / UserData) from the XML of an event record.
/// </summary>
/// <remarks>Works on the XML text, so it can be tested without a live event log.</remarks>
internal static class EventRecordMapper
{
    private const string UnnamedFieldPrefix = "Param";

    // Readable (not \u-escaped) text, so full-text search finds non-ASCII words inside the stored JSON.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// The fields of <c>EventData</c> (named <c>Data</c> elements; unnamed ones become Param1..n) or,
    /// for events that use it, the elements inside <c>UserData</c>. Empty when the XML has neither or is malformed.
    /// </summary>
    public static Dictionary<string, string> ParseEventData(string? xml)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(xml))
        {
            return fields;
        }

        XElement root;
        try
        {
            root = XElement.Parse(xml);
        }
        catch (XmlException)
        {
            return fields;
        }

        var eventData = root.Elements().FirstOrDefault(e => e.Name.LocalName == "EventData");
        if (eventData is not null)
        {
            var unnamed = 0;
            foreach (var data in eventData.Elements().Where(e => e.Name.LocalName == "Data"))
            {
                var name = (string?)data.Attribute("Name");
                if (string.IsNullOrEmpty(name))
                {
                    name = UnnamedFieldPrefix + (++unnamed).ToString(CultureInfo.InvariantCulture);
                }

                fields.TryAdd(name, data.Value);
            }

            return fields;
        }

        // UserData holds one provider-specific element whose children are the fields.
        var userData = root.Elements().FirstOrDefault(e => e.Name.LocalName == "UserData")?.Elements().FirstOrDefault();
        if (userData is not null)
        {
            foreach (var field in userData.Elements())
            {
                fields.TryAdd(field.Name.LocalName, field.Value);
            }
        }

        return fields;
    }

    /// <summary>
    /// The XML indented for reading (the event log returns it on one line); unchanged when it does not parse.
    /// </summary>
    public static string? FormatXml(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return xml;
        }

        try
        {
            return XElement.Parse(xml).ToString();
        }
        catch (XmlException)
        {
            return xml;
        }
    }

    /// <summary>The fields as a JSON object, or null when there are none.</summary>
    public static string? ToJson(IReadOnlyDictionary<string, string> fields) =>
        fields.Count == 0 ? null : JsonSerializer.Serialize(fields, JsonOptions);

    /// <summary>The fields stored by <see cref="ToJson"/>; empty for null or invalid JSON.</summary>
    public static Dictionary<string, string> FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions)
                   ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// A message built from the fields, for events whose provider message resources are not installed
    /// (typical for logs from another computer): "Name: value; Name: value".
    /// </summary>
    public static string? BuildFallbackMessage(IReadOnlyDictionary<string, string> fields)
    {
        var parts = fields
            .Where(f => !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => $"{f.Key}: {f.Value.Trim()}")
            .ToList();

        return parts.Count == 0 ? null : string.Join("; ", parts);
    }
}
