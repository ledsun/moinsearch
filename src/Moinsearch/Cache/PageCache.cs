using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moinsearch.Configuration;
using Moinsearch.Search;
using Moinsearch.XmlRpc;

namespace Moinsearch.Cache;

internal sealed class PageCache
{
    private const int CurrentFormatVersion = 1;
    private readonly string cacheDirectory;
    private readonly IPageCacheProtector protector;
    private readonly TimeProvider timeProvider;

    public PageCache()
        : this(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "moinsearch",
                "cache"),
            new DpapiPageCacheProtector(),
            TimeProvider.System)
    {
    }

    internal PageCache(string cacheDirectory, IPageCacheProtector protector, TimeProvider? timeProvider = null)
    {
        this.cacheDirectory = cacheDirectory;
        this.protector = protector;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<string> GetPageAsync(
        MoinsearchConfig config,
        MoinMoinSearchClient searchClient,
        string pageName,
        bool refreshCache,
        bool bypassCache,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (bypassCache)
        {
            return await searchClient
                .GetPageAsync(config.Username, config.Password, pageName, cancellationToken)
                .ConfigureAwait(false);
        }

        var identity = new CacheIdentity(config.Url.AbsoluteUri, config.Username, pageName);
        var cachePath = GetCachePath(identity);
        var entry = refreshCache
            ? null
            : await ReadCacheEntryAsync(cachePath, identity, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow().ToUniversalTime();

        if (entry is not null &&
            now < entry.NextCheckAtUtc &&
            entry.NextCheckAtUtc - now <= TimeSpan.FromDays(7))
        {
            return entry.PageText;
        }

        var snapshot = await searchClient
            .GetPageSnapshotAsync(
                config.Username,
                config.Password,
                pageName,
                entry?.PageVersion,
                cancellationToken)
            .ConfigureAwait(false);
        var pageText = snapshot.PageText ?? entry?.PageText;
        if (pageText is null)
        {
            throw new CommunicationException("キャッシュの更新に必要なページ本文がありません。");
        }

        var updatedEntry = new PageCacheEntry(
            CurrentFormatVersion,
            identity.WikiUrl,
            identity.Username,
            identity.PageName,
            snapshot.Version,
            snapshot.LastModifiedUtc.ToUniversalTime(),
            now + PageCachePolicy.GetTimeToLive(snapshot.LastModifiedUtc, now),
            pageText);
        await WriteCacheEntryAsync(cachePath, updatedEntry, cancellationToken).ConfigureAwait(false);
        return pageText;
    }

    public int Clear()
    {
        if (!Directory.Exists(cacheDirectory))
        {
            return 0;
        }

        var files = Directory.EnumerateFiles(cacheDirectory)
            .Where(path =>
                Path.GetExtension(path).Equals(".cache", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(path).Equals(".tmp", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (var file in files)
        {
            File.Delete(file);
        }

        return files.Length;
    }

    private string GetCachePath(CacheIdentity identity)
    {
        var cacheKey = $"{identity.WikiUrl}\n{identity.Username}\n{identity.PageName}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey)));
        return Path.Combine(cacheDirectory, $"{hash}.cache");
    }

    private async Task<PageCacheEntry?> ReadCacheEntryAsync(
        string cachePath,
        CacheIdentity identity,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(cachePath))
        {
            return null;
        }

        byte[]? plaintext = null;
        try
        {
            var protectedData = await File.ReadAllBytesAsync(cachePath, cancellationToken).ConfigureAwait(false);
            plaintext = protector.Unprotect(protectedData);
            var entry = JsonSerializer.Deserialize(plaintext, PageCacheJsonContext.Default.PageCacheEntry);
            if (entry is null ||
                entry.FormatVersion != CurrentFormatVersion ||
                entry.PageVersion < 0 ||
                entry.PageText is null ||
                entry.WikiUrl != identity.WikiUrl ||
                entry.Username != identity.Username ||
                entry.PageName != identity.PageName)
            {
                throw new JsonException("キャッシュデータの形式または対象ページが不正です。");
            }

            return entry;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or
                PlatformNotSupportedException)
        {
            Console.Error.WriteLine(
                $"警告: ページキャッシュを読み込めないためWikiから再取得します ({ex.GetType().Name})。");
            TryDeleteFile(cachePath);
            return null;
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private async Task WriteCacheEntryAsync(
        string cachePath,
        PageCacheEntry entry,
        CancellationToken cancellationToken)
    {
        byte[]? plaintext = null;
        string? temporaryPath = null;
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            plaintext = JsonSerializer.SerializeToUtf8Bytes(entry, PageCacheJsonContext.Default.PageCacheEntry);
            var protectedData = protector.Protect(plaintext);
            temporaryPath = Path.Combine(cacheDirectory, $"{Path.GetFileName(cachePath)}.{Guid.NewGuid():N}.tmp");
            await File.WriteAllBytesAsync(temporaryPath, protectedData, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, cachePath, overwrite: true);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or CryptographicException or
                PlatformNotSupportedException)
        {
            Console.Error.WriteLine(
                $"警告: ページキャッシュを保存できませんでした ({ex.GetType().Name})。");
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }

            if (temporaryPath is not null)
            {
                TryDeleteFile(temporaryPath);
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"警告: キャッシュファイルを削除できませんでした ({ex.GetType().Name})。");
        }
    }

    private sealed record CacheIdentity(string WikiUrl, string Username, string PageName);
}

internal sealed record PageCacheEntry(
    int FormatVersion,
    string WikiUrl,
    string Username,
    string PageName,
    int PageVersion,
    DateTimeOffset LastModifiedUtc,
    DateTimeOffset NextCheckAtUtc,
    string PageText);

[JsonSerializable(typeof(PageCacheEntry))]
internal partial class PageCacheJsonContext : JsonSerializerContext
{
}

internal static class PageCachePolicy
{
    public static TimeSpan GetTimeToLive(DateTimeOffset lastModifiedUtc, DateTimeOffset nowUtc)
    {
        var age = nowUtc.ToUniversalTime() - lastModifiedUtc.ToUniversalTime();
        if (age < TimeSpan.FromDays(1))
        {
            return TimeSpan.FromMinutes(5);
        }

        if (age < TimeSpan.FromDays(30))
        {
            return TimeSpan.FromHours(1);
        }

        if (age < TimeSpan.FromDays(180))
        {
            return TimeSpan.FromHours(12);
        }

        return TimeSpan.FromDays(7);
    }
}
