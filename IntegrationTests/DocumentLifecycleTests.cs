using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;
using DocumentManagementSystem;

namespace IntegrationTests;

public class DocumentLifecycleTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public DocumentLifecycleTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task FullDocumentLifecycle_Upload_Convert_Download_Delete()
    {
        var client = _factory.CreateClient();

        // 1. Dokument erstellen
        var pdfBytes = CreateMinimalPdf();
        var formData = new MultipartFormDataContent
        {
            { new StringContent("Integration Test Doc"), "title" },
            { new StringContent("PDF"), "format" },
            { new ByteArrayContent(pdfBytes), "file", "test.pdf" }
        };

        var createRes = await client.PostAsync("/api/documentmanagement", formData);
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var createJson = await createRes.Content.ReadAsStringAsync();
        using var createDoc = JsonDocument.Parse(createJson);
        var docId = createDoc.RootElement.GetProperty("id").GetInt32();
        Assert.Equal("Integration Test Doc", createDoc.RootElement.GetProperty("title").GetString());

        // 2. Dokument in Liste sehen
        var listRes = await client.GetAsync("/api/documentmanagement");
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var listJson = await listRes.Content.ReadAsStringAsync();
        using var listDoc = JsonDocument.Parse(listJson);
        Assert.True(listDoc.RootElement.GetArrayLength() > 0);

        // 3. Einzelnes Dokument abrufen
        var getRes = await client.GetAsync($"/api/documentmanagement/{docId}");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);

        // 4. Konvertierung anstoßen (PDF → HTML)
        var convertRes = await client.PostAsync(
            $"/api/documentmanagement/{docId}/convert",
            new StringContent("{\"targetFormat\":\"html\"}", System.Text.Encoding.UTF8, "application/json"));
        Assert.True(convertRes.StatusCode is HttpStatusCode.OK or HttpStatusCode.Accepted);

        // 5. Warten bis Konvertierung fertig
        var converted = await WaitForConversionAsync(client, docId, "html", TimeSpan.FromSeconds(30));
        Assert.NotNull(converted);

        // 6. Original herunterladen
        var originalRes = await client.GetAsync($"/api/documentmanagement/{docId}/download-original");
        Assert.Equal(HttpStatusCode.OK, originalRes.StatusCode);
        var originalBytes = await originalRes.Content.ReadAsByteArrayAsync();
        Assert.True(originalBytes.Length > 0);

        // 7. Dokument löschen
        var deleteRes = await client.DeleteAsync($"/api/documentmanagement/{docId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);

        // 8. Löschen verifizieren
        var notFoundRes = await client.GetAsync($"/api/documentmanagement/{docId}");
        Assert.Equal(HttpStatusCode.NotFound, notFoundRes.StatusCode);
    }

    [Fact]
    public async Task ConvertDocument_InvalidFormat_ReturnsBadRequest()
    {
        var client = _factory.CreateClient();

        var pdfBytes = CreateMinimalPdf();
        var formData = new MultipartFormDataContent
        {
            { new StringContent("Test"), "title" },
            { new StringContent("PDF"), "format" },
            { new ByteArrayContent(pdfBytes), "file", "test.pdf" }
        };

        var createRes = await client.PostAsync("/api/documentmanagement", formData);
        var createJson = await createRes.Content.ReadAsStringAsync();
        using var createDoc = JsonDocument.Parse(createJson);
        var docId = createDoc.RootElement.GetProperty("id").GetInt32();

        // PDF → DOCX ist nicht unterstützt
        var res = await client.PostAsync(
            $"/api/documentmanagement/{docId}/convert",
            new StringContent("{\"targetFormat\":\"docx\"}", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        await client.DeleteAsync($"/api/documentmanagement/{docId}");
    }

    [Fact]
    public async Task GetDocumentById_NonExistent_ReturnsNotFound()
    {
        var client = _factory.CreateClient();
        var res = await client.GetAsync("/api/documentmanagement/99999");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    private async Task<byte[]?> WaitForConversionAsync(
        HttpClient client, int docId, string format, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            var res = await client.GetAsync($"/api/documentmanagement/{docId}/download/{format}");
            if (res.StatusCode == HttpStatusCode.OK)
                return await res.Content.ReadAsByteArrayAsync();
            await Task.Delay(2000);
        }
        return null;
    }

    private static byte[] CreateMinimalPdf()
    {
        return Convert.FromBase64String(
            "JVBERi0xLjQKMSAwIG9iago8PC9UeXBlL0NhdGFsb2cvUGFnZXMgMiAwIFI+PgplbmRvYmoKMiAwIG9iago8PC9UeXBlL1BhZ2VzL0tpZHNbMyAwIFJdL0NvdW50IDE+PgplbmRvYmoKMyAwIG9iago8PC9UeXBlL1BhZ2UvUGFyZW50IDIgMCBSL01lZGlhQm94WzAgMCAyMTAgMjg4XS9SZXNvdXJjZXM8PC9Gb250PDwvRjEgNSAwIFI+Pj4+L0NvbnRlbnQgNCAwIFI+PgplbmRvYmoKNCAwIG9iago8PC9MZW5ndGggNDQ+PgpzdHJlYW0KQlQvRjEgMjQgVFQgNjAgNzAgVChIZWxsbykgRWUKZW5kc3RyZWFtCmVuZG9iago1IDAgb2JqCjw8L1R5cGUvRm9udC9TdWJ0eXBlL1R5cGUxL0Jhc2VGb250L0hlbHZldGljYS1FbmdsaXNoL0VuY29kaW5nL1dpbkFuc2lFbmNvZGluZz4+CmVuZG9iagoKeHJlZgowIDYKMDAwMDAwMDAwMCA2NTUzNSBmIAowMDAwMDAwMDE1IDAwMDAwIG4gCjAwMDAwMDAwNjYgMDAwMDAgbiAKMDAwMDAwMDEyOSAwMDAwMCBuIAowMDAwMDAwMjM1IDAwMDAwIG4gCjAwMDAwMDAyOTkgMDAwMDAgbiAKdHJhaWxlcgo8PC9TaXplIDYvUm9vdCAxIDAgUj4+CnN0YXJ0eHJlZgozNjQKJSVFT0YK");
    }
}   