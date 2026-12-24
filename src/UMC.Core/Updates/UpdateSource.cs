// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 UroborosCompany

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace UMC.Core.Updates;

/// <summary>Новая версия и файл, который подходит этой копии программы.</summary>
/// <param name="Page">Страница с описанием.</param>
/// <param name="Hash">SHA-256 файла.</param>
public sealed record Update(AppVersion Version, string Page, string FileName, string Url, long Size, string Hash);

/// <summary>Скачанный файл не совпал с контрольной суммой.</summary>
public sealed class DamagedUpdateException() : Exception("Контрольная сумма не совпала.");

/// <summary>Выпуски программы на GitHub. Ключей доступа нет, поэтому видны только открытые.</summary>
/// <param name="http">Свой нужен тестам.</param>
public sealed class UpdateSource(HttpClient? http = null)
{
    public const string Repository = "https://github.com/UroborosCompany/UMC";

    private const string List = "https://api.github.com/repos/UroborosCompany/UMC/releases?per_page=30";

    // Соединение может оборваться молча. Дольше ждать следующую порцию незачем.
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http = http ?? new HttpClient { Timeout = Silence };

    /// <summary>Самая новая версия новее нынешней; null, если такой нет.</summary>
    /// <exception cref="HttpRequestException">Нет связи, или GitHub отказал.</exception>
    public async Task<Update?> FindAsync(AppVersion current, bool isPortable, CancellationToken cancellationToken = default)
    {
        using var request = Request(List);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var releases = await response.Content.ReadFromJsonAsync<List<Release>>(cancellationToken).ConfigureAwait(false) ?? [];
        return releases
            .Where(r => !r.IsDraft && (!r.IsPreview || current.IsPreview))
            .Select(r => Read(r, isPortable))
            .OfType<Update>()
            .Where(u => u.Version.CompareTo(current) > 0)
            .MaxBy(u => u.Version);
    }

    /// <summary>Скачивает файл и сверяет его. Недокачанный или испорченный файл на диске не остаётся.</summary>
    /// <param name="onProgress">Сколько байтов уже есть.</param>
    /// <returns>Путь к файлу.</returns>
    /// <exception cref="DamagedUpdateException">Файл не совпал с контрольной суммой.</exception>
    public async Task<string> DownloadAsync(Update update, string folder, Action<long> onProgress, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, update.FileName);
        var temporary = path + ".part";
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            patience.CancelAfter(Silence);
            using var request = Request(update.Url);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, patience.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = File.Create(temporary))
            {
                await using var stream = await response.Content.ReadAsStreamAsync(patience.Token).ConfigureAwait(false);
                var buffer = new byte[1 << 17];
                for (long done = 0; ;)
                {
                    patience.CancelAfter(Silence);
                    var count = await stream.ReadAsync(buffer, patience.Token).ConfigureAwait(false);
                    if (count == 0)
                    {
                        break;
                    }

                    done += count;
                    if (done > update.Size)
                    {
                        throw new DamagedUpdateException();
                    }

                    hash.AppendData(buffer, 0, count);
                    await file.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    onProgress(done);
                }
            }

            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Hash, StringComparison.OrdinalIgnoreCase))
            {
                throw new DamagedUpdateException();
            }

            File.Move(temporary, path, overwrite: true);
            return path;
        }
        catch (Exception e)
        {
            File.Delete(temporary);
            if (e is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new HttpRequestException("GitHub перестал отвечать.", e);
            }

            throw;
        }
    }

    private static HttpRequestMessage Request(string url)
    {
        // Без этого заголовка GitHub не отвечает.
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.Name, AppInfo.Version));
        return request;
    }

    private static Update? Read(Release release, bool isPortable)
    {
        const string HashKind = "sha256:";
        if (!AppVersion.TryParse(release.Tag, out var version))
        {
            return null;
        }

        var name = $"{AppInfo.Name}-{version}-{(isPortable ? "portable.zip" : "setup.exe")}";
        return release.Files.Find(f => f.Name == name) is { Hash: { } hash } file
            && hash.StartsWith(HashKind, StringComparison.Ordinal)
            && file.Url.StartsWith($"{Repository}/releases/download/", StringComparison.Ordinal)
                ? new Update(version, $"{Repository}/releases/tag/{release.Tag}", name, file.Url, file.Size, hash[HashKind.Length..])
                : null;
    }

    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string Tag,
        [property: JsonPropertyName("draft")] bool IsDraft,
        [property: JsonPropertyName("prerelease")] bool IsPreview,
        [property: JsonPropertyName("assets")] List<ReleaseFile> Files);

    private sealed record ReleaseFile(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Hash,
        [property: JsonPropertyName("browser_download_url")] string Url);
}
