using System.Net;
using System.Text;
using Moinsearch.Cache;
using Moinsearch.Configuration;
using Moinsearch.Search;
using Moinsearch.Tests.TestSupport;
using Moinsearch.XmlRpc;

namespace Moinsearch.Tests.Cache;

public class PageCacheTests
{
    private const string TokenResponse =
        """
        <?xml version="1.0"?>
        <methodResponse><params><param><value><string>TOKEN123</string></value></param></params></methodResponse>
        """;

    private const string DeleteTokenResponse =
        """
        <?xml version="1.0"?>
        <methodResponse><params><param><value><boolean>1</boolean></value></param></params></methodResponse>
        """;

    private static readonly MoinsearchConfig Config = new(
        new Uri("https://wiki.example.com/"),
        new Uri("https://wiki.example.com/?action=xmlrpc2"),
        "user",
        "pass");

    [Fact]
    public async Task GetPageAsync_UsesCacheUntilRecheckAndSkipsBodyWhenVersionIsUnchanged()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var directory = CreateTempDirectory();
        var handler = FakeHttpMessageHandler.Sequential(
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, TokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageInfoResponse(1, "20200101T00:00:00")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageVersionResponse("page v1")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, DeleteTokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, TokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageInfoResponse(1, "20200101T00:00:00")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, DeleteTokenResponse));

        using var httpClient = new HttpClient(handler);
        var client = new MoinMoinSearchClient(new XmlRpcClient(httpClient, Config.XmlRpcEndpoint));
        var cache = new PageCache(directory, new TestPageCacheProtector(), clock);

        try
        {
            var firstPage = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: false, CancellationToken.None);
            Assert.Equal("page v1", firstPage);
            Assert.Equal(4, handler.ReceivedRequestBodies.Count);
            Assert.Single(Directory.GetFiles(directory, "*.cache"));

            var cachedPage = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: false, CancellationToken.None);
            Assert.Equal("page v1", cachedPage);
            Assert.Equal(4, handler.ReceivedRequestBodies.Count);

            clock.Advance(TimeSpan.FromDays(8));
            var revalidatedPage = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: false, CancellationToken.None);
            Assert.Equal("page v1", revalidatedPage);
            Assert.Equal(7, handler.ReceivedRequestBodies.Count);
            Assert.Contains("getPageInfo", handler.ReceivedRequestBodies[5]);
            Assert.DoesNotContain("getPageVersion", handler.ReceivedRequestBodies[5]);

            var cachedAgain = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: false, CancellationToken.None);
            Assert.Equal("page v1", cachedAgain);
            Assert.Equal(7, handler.ReceivedRequestBodies.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task GetPageAsync_RefetchesBodyWhenVersionChanges()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var directory = CreateTempDirectory();
        var handler = FakeHttpMessageHandler.Sequential(
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, TokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageInfoResponse(1, "20200101T00:00:00")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageVersionResponse("page v1")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, DeleteTokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, TokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageInfoResponse(2, "20260109T00:00:00")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageVersionResponse("page v2")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, DeleteTokenResponse));

        using var httpClient = new HttpClient(handler);
        var client = new MoinMoinSearchClient(new XmlRpcClient(httpClient, Config.XmlRpcEndpoint));
        var cache = new PageCache(directory, new TestPageCacheProtector(), clock);

        try
        {
            var firstPage = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: false, CancellationToken.None);
            Assert.Equal("page v1", firstPage);

            clock.Advance(TimeSpan.FromDays(8));
            var updatedPage = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: false, CancellationToken.None);
            Assert.Equal("page v2", updatedPage);
            Assert.Contains("<int>2</int>", handler.ReceivedRequestBodies[6]);
            Assert.Equal(8, handler.ReceivedRequestBodies.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task GetPageAsync_RefreshOptionFetchesAndReplacesCache()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var directory = CreateTempDirectory();
        var handler = FakeHttpMessageHandler.Sequential(
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, TokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageInfoResponse(1, "20200101T00:00:00")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageVersionResponse("page v1")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, DeleteTokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, TokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageInfoResponse(1, "20200101T00:00:00")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildPageVersionResponse("page v1 refreshed")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, DeleteTokenResponse));

        using var httpClient = new HttpClient(handler);
        var client = new MoinMoinSearchClient(new XmlRpcClient(httpClient, Config.XmlRpcEndpoint));
        var cache = new PageCache(directory, new TestPageCacheProtector(), clock);

        try
        {
            await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: false, CancellationToken.None);
            var refreshedPage = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: true, bypassCache: false, CancellationToken.None);

            Assert.Equal("page v1 refreshed", refreshedPage);
            Assert.Equal(8, handler.ReceivedRequestBodies.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task GetPageAsync_NoCacheBypassesCacheAndDoesNotCreateIt()
    {
        var directory = CreateTempDirectory();
        var handler = FakeHttpMessageHandler.Sequential(
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, TokenResponse),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, BuildSimpleGetPageResponse("fresh page")),
            _ => FakeHttpMessageHandler.XmlResponse(HttpStatusCode.OK, DeleteTokenResponse));

        using var httpClient = new HttpClient(handler);
        var client = new MoinMoinSearchClient(new XmlRpcClient(httpClient, Config.XmlRpcEndpoint));
        var cache = new PageCache(directory, new TestPageCacheProtector());

        try
        {
            var page = await cache.GetPageAsync(
                Config, client, "Page", refreshCache: false, bypassCache: true, CancellationToken.None);

            Assert.Equal("fresh page", page);
            Assert.Empty(Directory.GetFiles(directory));
            Assert.Equal(3, handler.ReceivedRequestBodies.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Clear_RemovesCacheAndTemporaryFilesOnly()
    {
        var directory = CreateTempDirectory();
        var cache = new PageCache(directory, new TestPageCacheProtector());
        var cacheFile = Path.Combine(directory, "page.cache");
        var temporaryFile = Path.Combine(directory, "page.tmp");
        var otherFile = Path.Combine(directory, "keep.txt");
        File.WriteAllText(cacheFile, "encrypted");
        File.WriteAllText(temporaryFile, "encrypted");
        File.WriteAllText(otherFile, "keep");

        try
        {
            Assert.Equal(2, cache.Clear());
            Assert.Equal("keep.txt", Path.GetFileName(Assert.Single(Directory.GetFiles(directory))));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void GetTimeToLive_ScalesWithTimeSinceLastModification()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromMinutes(5), PageCachePolicy.GetTimeToLive(now.AddHours(-12), now));
        Assert.Equal(TimeSpan.FromHours(1), PageCachePolicy.GetTimeToLive(now.AddDays(-7), now));
        Assert.Equal(TimeSpan.FromHours(12), PageCachePolicy.GetTimeToLive(now.AddDays(-60), now));
        Assert.Equal(TimeSpan.FromDays(7), PageCachePolicy.GetTimeToLive(now.AddDays(-200), now));
        Assert.Equal(TimeSpan.FromMinutes(5), PageCachePolicy.GetTimeToLive(now.AddDays(1), now));
    }

    [Fact]
    public void DpapiPageCacheProtector_RoundTripsForCurrentUser()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var protector = new DpapiPageCacheProtector();
        var plaintext = Encoding.UTF8.GetBytes("private wiki text");
        var protectedData = protector.Protect(plaintext);

        Assert.NotEqual(Encoding.UTF8.GetString(plaintext), Encoding.UTF8.GetString(protectedData));
        Assert.Equal(plaintext, protector.Unprotect(protectedData));
    }

    private static string BuildPageInfoResponse(int version, string lastModified)
    {
        var pageInfo = $"""
            <struct>
              <member><name>name</name><value><string>Page</string></value></member>
              <member><name>lastModified</name><value><dateTime.iso8601>{lastModified}</dateTime.iso8601></value></member>
              <member><name>author</name><value><string>editor</string></value></member>
              <member><name>version</name><value><int>{version}</int></value></member>
            </struct>
            """;

        return BuildMulticallResponse(pageInfo);
    }

    private static string BuildPageVersionResponse(string pageText) =>
        BuildMulticallResponse($"<string>{pageText}</string>");

    private static string BuildMulticallResponse(string methodResult)
    {
        var authEntry =
            "<value><array><data><value><string>SUCCESS</string></value></data></array></value>";
        var methodEntry = $"<value><array><data><value>{methodResult}</value></data></array></value>";
        return $"""
            <?xml version="1.0"?>
            <methodResponse><params><param><value><array><data>{authEntry}{methodEntry}</data></array></value></param></params></methodResponse>
            """;
    }

    private static string BuildSimpleGetPageResponse(string pageText) =>
        $"""
        <?xml version="1.0"?>
        <methodResponse><params><param><value><array><data>
          <value><array><data><value><string>SUCCESS</string></value></data></array></value>
          <value><array><data><value><string>{pageText}</string></value></data></array></value>
        </data></array></value></param></params></methodResponse>
        """;

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"moinsearch-cache-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class TestPageCacheProtector : IPageCacheProtector
    {
        public byte[] Protect(byte[] plaintext) => Encoding.UTF8.GetBytes(Convert.ToBase64String(plaintext));

        public byte[] Unprotect(byte[] protectedData) =>
            Convert.FromBase64String(Encoding.UTF8.GetString(protectedData));
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialTime) : TimeProvider
    {
        private DateTimeOffset currentTime = initialTime;

        public override DateTimeOffset GetUtcNow() => currentTime;

        public void Advance(TimeSpan duration) => currentTime = currentTime.Add(duration);
    }
}
