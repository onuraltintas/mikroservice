using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SiteManagement.IntegrationTests;

/// <summary>07.12.2026: the unit-and-resident list from the downloadable Excel template.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class UnitImportTests(SiteManagementHost host)
{
    private static string Url(Guid id, string path) => $"/api/site-management/v1/properties/{id}{path}";

    private static MultipartFormDataContent File(byte[] bytes, string name)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(content, "file", name);
        return form;
    }

    [Fact]
    public async Task The_template_filled_with_its_examples_creates_the_units_and_residents_once()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Imp {Guid.NewGuid():N}"[..10]);
        var client = host.Client(manager);

        var template = await client.GetAsync(Url(id, "/units/import-template"));
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", template.Content.Headers.ContentType?.MediaType);
        Assert.Contains("site-takip-daire-sakin-sablonu.xlsx", template.Content.Headers.ContentDisposition?.ToString());
        var bytes = await template.Content.ReadAsByteArrayAsync();

        var first = await client.PostAsync(Url(id, "/units/import"), File(bytes, "sablon.xlsx"));
        var text = await first.Content.ReadAsStringAsync();
        Assert.True(first.IsSuccessStatusCode, text);
        var result = JsonDocument.Parse(text).RootElement;
        Assert.Equal(3, result.GetProperty("createdUnits").GetInt32());
        Assert.Equal(4, result.GetProperty("createdOccupancies").GetInt32());

        await using (var db = host.NewDb())
        {
            var tenant = await db.UnitOccupancies.SingleAsync(o => o.PropertyId == id && o.FullName == "Mehmet Kaya");
            Assert.Equal("0535 777 88 99", tenant.PhoneNumber);
            var unit = await db.Units.SingleAsync(u => u.Id == tenant.UnitId);
            Assert.Equal(95m, unit.AreaSquareMeters);
            Assert.Equal(0.04m, unit.LandShareRatio);
        }

        var again = JsonDocument.Parse(await (await client.PostAsync(Url(id, "/units/import"), File(bytes, "sablon.xlsx"))).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(0, again.GetProperty("createdUnits").GetInt32());
        Assert.Equal(3, again.GetProperty("skippedDuplicates").GetInt32());
    }

    [Fact]
    public async Task An_old_xls_or_an_empty_file_is_refused_with_a_reason()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Imp {Guid.NewGuid():N}"[..10]);
        var client = host.Client(manager);

        var xls = await client.PostAsync(Url(id, "/units/import"), File([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0], "eski.xls"));
        Assert.Equal(HttpStatusCode.BadRequest, xls.StatusCode);
        Assert.Equal("Import.OldExcel", JsonDocument.Parse(await xls.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());

        var empty = await client.PostAsync(Url(id, "/units/import"), File("Blok;Daire No\n"u8.ToArray(), "bos.csv"));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("bulunamadı", JsonDocument.Parse(await empty.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString());
    }
}
