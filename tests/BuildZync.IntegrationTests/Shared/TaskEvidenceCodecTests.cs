using System.Text.Json;
using BuildZync.Api.Endpoints.Shared;
using Xunit;

namespace BuildZync.IntegrationTests.Shared;

public sealed class TaskEvidenceCodecTests
{
    [Fact]
    public void PartitionEvidence_Separates_Photos_And_FileAsset_Documents()
    {
        var docEntry = TaskEvidenceCodec.EncodeDocumentEntry(
            "/v1/files/ast_cube_01/download-url",
            "slab-cube-test.pdf",
            "application/pdf",
            "ast_cube_01");

        var rawJson = JsonSerializer.Serialize(new[]
        {
            "data:image/jpeg;base64,abc123",
            "https://cdn.buildzync.test/rebar.webp",
            docEntry
        });

        var (photos, documents) = TaskEvidenceCodec.PartitionEvidence(rawJson);

        Assert.Equal(2, photos.Length);
        Assert.Equal("data:image/jpeg;base64,abc123", photos[0]);
        Assert.Equal("https://cdn.buildzync.test/rebar.webp", photos[1]);

        Assert.Single(documents);
        Assert.Equal("/v1/files/ast_cube_01/download-url", documents[0].Url);
        Assert.Equal("slab-cube-test.pdf", documents[0].FileName);
        Assert.Equal("application/pdf", documents[0].MimeType);
        Assert.Equal("ast_cube_01", documents[0].FileAssetId);
    }

    [Fact]
    public void PartitionEvidence_Parses_Offline_DataUri_Documents_With_Name()
    {
        var docEntry = TaskEvidenceCodec.EncodeDocumentEntry(
            "data:application/vnd.openxmlformats-officedocument.wordprocessingml.document;base64,UEsDBBQ=",
            "qa-inspection-checklist.docx",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document");

        var rawJson = JsonSerializer.Serialize(new[] { "data:image/png;base64,xyz", docEntry });

        var (photos, documents) = TaskEvidenceCodec.PartitionEvidence(rawJson);

        Assert.Single(photos);
        Assert.Equal("data:image/png;base64,xyz", photos[0]);

        Assert.Single(documents);
        Assert.Equal("qa-inspection-checklist.docx", documents[0].FileName);
        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", documents[0].MimeType);
        Assert.Null(documents[0].FileAssetId);
    }
}
