using System.Text.Json;
using System.Text.RegularExpressions;

namespace BuildZync.Api.Endpoints.Shared;

public sealed record TaskEvidenceDocumentDto(
    string Url,
    string FileName,
    string MimeType,
    string? FileAssetId = null);

public static partial class TaskEvidenceCodec
{
    private static readonly string[] DocumentExtensions =
        [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt", ".dwg", ".dxf"];

    [GeneratedRegex(@"^/v1/files/([^/?#]+)/download-url", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FileDownloadPathRegex();

    [GeneratedRegex(@"^data:([^;,]+)(?:;name=([^;,]+))?(?:;base64)?,", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DataUriHeaderRegex();

    public static string EncodeDocumentEntry(
        string url,
        string? fileName,
        string? mimeType,
        string? fileAssetId = null)
    {
        var trimmedUrl = (url ?? string.Empty).Trim();
        var cleanName = string.IsNullOrWhiteSpace(fileName) ? "document.pdf" : Path.GetFileName(fileName.Trim());
        var cleanMime = string.IsNullOrWhiteSpace(mimeType) ? InferMimeType(cleanName) : mimeType.Trim();

        if (trimmedUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            if (!trimmedUrl.Contains(";name=", StringComparison.OrdinalIgnoreCase))
            {
                var base64Idx = trimmedUrl.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
                if (base64Idx > 0)
                {
                    return $"{trimmedUrl[..base64Idx]};name={Uri.EscapeDataString(cleanName)}{trimmedUrl[base64Idx..]}";
                }
            }
            return trimmedUrl;
        }

        if (string.IsNullOrWhiteSpace(trimmedUrl) && !string.IsNullOrWhiteSpace(fileAssetId))
        {
            trimmedUrl = $"/v1/files/{Uri.EscapeDataString(fileAssetId.Trim())}/download-url";
        }

        var separator = trimmedUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var query = $"bzDoc=1&filename={Uri.EscapeDataString(cleanName)}&mime={Uri.EscapeDataString(cleanMime)}";
        if (!string.IsNullOrWhiteSpace(fileAssetId))
        {
            query += $"&assetId={Uri.EscapeDataString(fileAssetId.Trim())}";
        }
        return $"{trimmedUrl}{separator}{query}";
    }

    public static (string[] Photos, TaskEvidenceDocumentDto[] Documents) PartitionEvidence(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return ([], []);
        }

        string[] entries = [];
        try
        {
            entries = JsonSerializer.Deserialize<string[]>(rawJson, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
        catch (JsonException)
        {
            return ([], []);
        }

        var photos = new List<string>();
        var documents = new List<TaskEvidenceDocumentDto>();

        foreach (var raw in entries)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var entry = raw.Trim();

            if (TryParseDocument(entry, out var doc))
            {
                documents.Add(doc);
            }
            else
            {
                photos.Add(entry);
            }
        }

        return (photos.ToArray(), documents.ToArray());
    }

    private static bool TryParseDocument(string entry, out TaskEvidenceDocumentDto document)
    {
        if (entry.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            if (entry.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                document = default!;
                return false;
            }

            var m = DataUriHeaderRegex().Match(entry);
            var mime = m.Success ? m.Groups[1].Value : "application/pdf";
            var encodedName = m.Success && m.Groups[2].Success ? m.Groups[2].Value : string.Empty;
            var name = !string.IsNullOrWhiteSpace(encodedName)
                ? Uri.UnescapeDataString(encodedName)
                : $"attachment{InferExtension(mime)}";
            document = new TaskEvidenceDocumentDto(entry, name, mime, null);
            return true;
        }

        var queryIdx = entry.IndexOf('?', StringComparison.Ordinal);
        var pathPart = queryIdx >= 0 ? entry[..queryIdx] : entry;
        var queryPart = queryIdx >= 0 ? entry[(queryIdx + 1)..] : string.Empty;
        var queryValues = ParseQueryString(queryPart);

        var hasDocFlag = queryValues.TryGetValue("bzDoc", out var flagVal) && flagVal == "1";
        var hasDocExt = DocumentExtensions.Any(ext => pathPart.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

        if (!hasDocFlag && !hasDocExt)
        {
            document = default!;
            return false;
        }

        var fileAssetId = queryValues.TryGetValue("assetId", out var qAsset) && !string.IsNullOrWhiteSpace(qAsset)
            ? qAsset
            : ExtractFileAssetId(pathPart);

        var fileName = queryValues.TryGetValue("filename", out var qName) && !string.IsNullOrWhiteSpace(qName)
            ? qName
            : Path.GetFileName(pathPart);
        if (string.IsNullOrWhiteSpace(fileName) || string.Equals(fileName, "download-url", StringComparison.OrdinalIgnoreCase))
        {
            fileName = "supporting-document.pdf";
        }

        var mimeType = queryValues.TryGetValue("mime", out var qMime) && !string.IsNullOrWhiteSpace(qMime)
            ? qMime
            : InferMimeType(fileName);

        var cleanUrl = !string.IsNullOrWhiteSpace(fileAssetId) && pathPart.StartsWith("/v1/files/", StringComparison.OrdinalIgnoreCase)
            ? pathPart
            : StripDocMetadataParams(entry);

        document = new TaskEvidenceDocumentDto(cleanUrl, fileName, mimeType, fileAssetId);
        return true;
    }

    private static string StripDocMetadataParams(string entry)
    {
        var queryIdx = entry.IndexOf('?', StringComparison.Ordinal);
        if (queryIdx < 0) return entry;
        var basePart = entry[..queryIdx];
        var kept = entry[(queryIdx + 1)..]
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair =>
            {
                var eq = pair.IndexOf('=', StringComparison.Ordinal);
                var k = eq >= 0 ? pair[..eq] : pair;
                return k is not ("bzDoc" or "filename" or "mime" or "assetId");
            })
            .ToArray();
        return kept.Length == 0 ? basePart : $"{basePart}?{string.Join('&', kept)}";
    }

    private static string? ExtractFileAssetId(string path)
    {
        var match = FileDownloadPathRegex().Match(path);
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : null;
    }

    private static Dictionary<string, string> ParseQueryString(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query)) return dict;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=', StringComparison.Ordinal);
            if (idx <= 0) continue;
            var key = Uri.UnescapeDataString(pair[..idx]);
            var val = Uri.UnescapeDataString(pair[(idx + 1)..]);
            dict[key] = val;
        }
        return dict;
    }

    private static string InferMimeType(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".pdf" => "application/pdf",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xls" => "application/vnd.ms-excel",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".csv" => "text/csv",
            ".txt" => "text/plain",
            ".dwg" => "application/acad",
            ".dxf" => "application/dxf",
            _ => "application/pdf"
        };
    }

    private static string InferExtension(string mimeType) => mimeType.ToLowerInvariant() switch
    {
        "application/pdf" => ".pdf",
        "application/msword" => ".doc",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => ".docx",
        "application/vnd.ms-excel" => ".xls",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" => ".xlsx",
        "text/csv" => ".csv",
        "text/plain" => ".txt",
        _ => ".pdf"
    };
}
