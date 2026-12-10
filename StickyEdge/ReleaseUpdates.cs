using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StickyEdge
{
    public static class ReleaseUpdates
    {
        public static Version? RunningVersion(bool isRelease, string? informationalVersion)
        {
            if (!isRelease || informationalVersion == null) return null;
            return ParseVersion(informationalVersion.Split('+', 2)[0]);
        }

        private static Version? ParseVersion(string value) =>
            Version.TryParse(value, out var version) && version.Build >= 0 && version.Revision < 0
                && value == version.ToString() ? version : null;

        public static string ReleaseUrl(Version version) =>
            $"https://github.com/sfeelBot/StickyEdge/releases/tag/v{version}";

        public static async Task<Version?> CheckAsync(HttpClient client, Version runningVersion, CancellationToken cancellationToken)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    "https://api.github.com/repos/sfeelBot/StickyEdge/releases/latest");
                request.Headers.UserAgent.Add(new ProductInfoHeaderValue("StickyEdge", runningVersion.ToString()));
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return null;

                using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var release = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (release.RootElement.ValueKind != JsonValueKind.Object ||
                    !release.RootElement.TryGetProperty("tag_name", out var name) || name.ValueKind != JsonValueKind.String ||
                    name.GetString() is not { } tag || !tag.StartsWith('v')) return null;

                var version = ParseVersion(tag[1..]);
                return version > runningVersion ? version : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException)
            {
                return null;
            }
        }
    }
}
