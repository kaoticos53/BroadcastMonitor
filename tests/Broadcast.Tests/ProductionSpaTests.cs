using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace Broadcast.Tests;

public sealed class ProductionSpaTests
{
    [Fact]
    public async Task ProductionEnvironment_ServesStaticFilesAndSpaFallback_CreatesSqliteDir_AndReturns404ForUnknownApi()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"broadcast_spa_test_{Guid.NewGuid():N}");
        var webRoot = Path.Combine(tempRoot, "wwwroot");
        var assetsDir = Path.Combine(webRoot, "assets");
        var dbPath = Path.Combine(tempRoot, "nested", "data", "broadcast.db");

        Directory.CreateDirectory(assetsDir);
        await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), "<!doctype html><div id=\"root\">SPA</div>");
        await File.WriteAllTextAsync(Path.Combine(assetsDir, "app.js"), "console.log('broadcast-ok');");

        try
        {
            await using var factory = new ProductionSpaFactory(webRoot, $"Data Source={dbPath}");
            using var client = factory.CreateClient();

            Assert.True(File.Exists(dbPath));

            var rootResponse = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, rootResponse.StatusCode);
            var rootBody = await rootResponse.Content.ReadAsStringAsync();
            Assert.Contains("<div id=\"root\">SPA</div>", rootBody);

            var assetResponse = await client.GetAsync("/assets/app.js");
            Assert.Equal(HttpStatusCode.OK, assetResponse.StatusCode);
            var assetBody = await assetResponse.Content.ReadAsStringAsync();
            Assert.Contains("broadcast-ok", assetBody);

            var spaRouteResponse = await client.GetAsync("/signal-flow");
            Assert.Equal(HttpStatusCode.OK, spaRouteResponse.StatusCode);
            var spaRouteBody = await spaRouteResponse.Content.ReadAsStringAsync();
            Assert.Contains("<div id=\"root\">SPA</div>", spaRouteBody);

            var healthResponse = await client.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
            var healthBody = await healthResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"status\":\"ok\"", healthBody);

            var missingApiResponse = await client.GetAsync("/api/does-not-exist");
            Assert.Equal(HttpStatusCode.NotFound, missingApiResponse.StatusCode);
            var missingApiBody = await missingApiResponse.Content.ReadAsStringAsync();
            Assert.DoesNotContain("<div id=\"root\">SPA</div>", missingApiBody);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private sealed class ProductionSpaFactory(string webRoot, string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseWebRoot(webRoot);
            builder.UseSetting("Simulation:Enabled", "false");
            builder.UseSetting("ConnectionStrings:BroadcastDb", connectionString);
        }
    }
}
