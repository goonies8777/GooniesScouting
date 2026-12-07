using System.IO.Compression;
using System.Text;
using System.Text.Json;
using GooniesScouting.Core.Models;
using QRCoder;

namespace GooniesScouting.Core.Services;

public sealed record QrPayloadBundle(
    string EncodedPayload,
    int RecordCount,
    int CompressedByteLength,
    byte[] QrPngBytes);

public sealed class QrTransferService
{
    public const string PayloadPrefix = "GS1:";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    /// <summary>
    /// Compresses MatchScoutRecords using UTF-8 JSON -> GZip -> Base64 for offline pit QR code transfer.
    /// </summary>
    public string EncodeRecords(IEnumerable<MatchScoutRecord> records)
    {
        var dtos = records.Select(SupabaseMatchDto.FromLocalRecord).ToList();
        var json = JsonSerializer.Serialize(dtos, JsonOptions);
        var rawBytes = Encoding.UTF8.GetBytes(json);

        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(rawBytes, 0, rawBytes.Length);
        }

        var compressed = output.ToArray();
        return PayloadPrefix + Convert.ToBase64String(compressed);
    }

    /// <summary>
    /// Decodes a GS1: GZip+Base64 payload scanned or pasted from another scouting device.
    /// </summary>
    public List<MatchScoutRecord> DecodeRecords(string encodedPayload)
    {
        if (string.IsNullOrWhiteSpace(encodedPayload))
        {
            return new List<MatchScoutRecord>();
        }

        var trimmed = encodedPayload.Trim();
        if (trimmed.StartsWith(PayloadPrefix, StringComparison.Ordinal))
        {
            trimmed = trimmed[PayloadPrefix.Length..];
        }

        var compressed = Convert.FromBase64String(trimmed);
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        var json = reader.ReadToEnd();

        var dtos = JsonSerializer.Deserialize<List<SupabaseMatchDto>>(json, JsonOptions) ?? new List<SupabaseMatchDto>();
        return dtos.Select(d => d.ToLocalRecord(isSynced: false)).ToList();
    }

    /// <summary>
    /// Builds a PNG QR code image representing the GZip+Base64 encoded unsynced records.
    /// </summary>
    public QrPayloadBundle GenerateQrBundle(IReadOnlyCollection<MatchScoutRecord> records, int pixelsPerModule = 8)
    {
        var encoded = EncodeRecords(records);
        var byteLen = Encoding.UTF8.GetByteCount(encoded);

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(encoded, QRCodeGenerator.ECCLevel.L);
        using var qrCode = new PngByteQRCode(data);
        var pngBytes = qrCode.GetGraphic(
            pixelsPerModule,
            darkColorRgba: new byte[] { 15, 17, 23, 255 },
            lightColorRgba: new byte[] { 248, 250, 252, 255 });

        return new QrPayloadBundle(encoded, records.Count, byteLen, pngBytes);
    }
}
