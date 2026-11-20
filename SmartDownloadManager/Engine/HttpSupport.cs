using System.IO;
using NovaDM.Helpers;
using NovaDM.Models;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace NovaDM.Engine;

internal sealed record ProbeResult(long TotalBytes, bool SupportsRanges, string FileName, string? ETag, string? LastModified);

internal sealed class DownloadHttpException : Exception
{
    public HttpStatusCode StatusCode { get; }

    public DownloadHttpException(HttpStatusCode statusCode, string? message = null)
        : base(message ?? $"Server returned {(int)statusCode} {statusCode}.")
    {
        StatusCode = statusCode;
    }

    public bool IsTransient => (int)StatusCode is 408 or 429 or >= 500;
}

internal static class HttpRequestFactory
{
    public const string DefaultUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";

    public static HttpRequestMessage Create(DownloadItem item, long? from, long? to, bool useIfRange)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, item.Url);
        request.Headers.TryAddWithoutValidation("User-Agent",
            string.IsNullOrWhiteSpace(item.UserAgent) ? DefaultUserAgent : item.UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "*/*");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "identity"); // byte ranges must map 1:1 to the file

        if (Uri.TryCreate(item.Referer, UriKind.Absolute, out var referer))
            request.Headers.Referrer = referer;
        if (!string.IsNullOrWhiteSpace(item.Cookie))
            request.Headers.TryAddWithoutValidation("Cookie", item.Cookie);

        if (from.HasValue)
        {
            request.Headers.Range = new RangeHeaderValue(from, to);
            if (useIfRange && EntityTagHeaderValue.TryParse(item.ETag, out var tag) && !tag.IsWeak)
                request.Headers.IfRange = new RangeConditionHeaderValue(tag);
        }
        return request;
    }
}

internal static class HttpProber
{
    /// <summary>Sends GET "Range: bytes=0-0" and reads headers only: size, range support, file name, validators.</summary>
    public static async Task<ProbeResult> ProbeAsync(HttpClient http, DownloadItem item, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));

            using var request = HttpRequestFactory.Create(item, 0, 0, useIfRange: false);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            long total;
            bool ranges;
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                total = response.Content.Headers.ContentRange?.Length ?? -1;
                ranges = total > 0;
            }
            else if (response.IsSuccessStatusCode)
            {
                total = response.Content.Headers.ContentLength ?? -1;
                ranges = false;
            }
            else
            {
                throw new DownloadHttpException(response.StatusCode);
            }

            var disposition = response.Content.Headers.ContentDisposition;
            string? name = (disposition?.FileNameStar ?? disposition?.FileName)?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(name))
            {
                var uri = response.RequestMessage?.RequestUri ?? new Uri(item.Url);
                name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
            }

            return new ProbeResult(
                total,
                ranges,
                FileNameHelper.Sanitize(name),
                response.Headers.ETag?.ToString(),
                response.Content.Headers.LastModified?.ToString("R"));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The server did not respond in time.");
        }
    }
}