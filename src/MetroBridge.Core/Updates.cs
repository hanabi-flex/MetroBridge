using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MetroBridge
{
    public sealed record Release(Version Version, Uri Page);

    /// <summary>Asks GitHub for the latest stable release. Nothing is downloaded or installed.</summary>
    public static partial class Updates
    {
        public static readonly Uri Repository = new("https://github.com/hanabi-flex/MetroBridge");
        // GitHub redirects this to the latest release that is neither a draft nor a pre-release. Unlike its API, the page
        // has no hourly limit that everyone behind the same address shares.
        private static readonly Uri Latest = new(Repository + "/releases/latest");

        /// <summary>Returns null when the latest release is not newer than the running version.</summary>
        /// <exception cref="HttpRequestException">GitHub could not be reached or has no answer.</exception>
        /// <exception cref="TaskCanceledException">GitHub did not answer in time.</exception>
        /// <exception cref="InvalidDataException">The answer does not lead to a release.</exception>
        public static async Task<Release> FindNewerAsync(Version running, HttpMessageHandler handler = null)
        {
            using var client = new HttpClient(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(15) };
            using var request = new HttpRequestMessage(HttpMethod.Head, Latest) { Headers = { { "User-Agent", "MetroBridge" } } };
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var page = response.RequestMessage.RequestUri;
            if (page.Host != Repository.Host || ReleasePath().Match(page.AbsolutePath) is not { Success: true } match || !Version.TryParse(match.Groups[2].Value, out var latest))
                throw new InvalidDataException("Unexpected release page: " + page);
            return latest > ThreeParts(running) ? new Release(latest, new Uri(Repository + "/releases/tag/" + match.Groups[1].Value)) : null;
        }

        // A version with a revision of 0 would count as newer than the same version without one.
        private static Version ThreeParts(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

        [GeneratedRegex(@"^/[^/]+/[^/]+/releases/tag/(v?(\d+\.\d+\.\d+))$")]
        private static partial Regex ReleasePath();
    }
}
