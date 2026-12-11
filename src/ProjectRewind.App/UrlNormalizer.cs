using System.Text;

namespace ProjectRewind.App;

internal static class UrlNormalizer
{
    private static readonly HashSet<string> ExactTrackingParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid",
        "gclid",
        "ref",
        "ref_src",
        "mc_cid",
        "mc_eid",
        "igshid",
        "yclid"
    };

    private static readonly string[] InternalNoisePrefixes =
    {
        "chrome://newtab",
        "chrome://new-tab-page",
        "edge://newtab",
        "brave://newtab",
        "vivaldi://newtab",
        "about:blank",
        "chrome-extension://",
        "extension://",
        "moz-extension://",
        "devtools://"
    };

    internal static bool IsNoiseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        string trimmed = url.Trim();
        foreach (string prefix in InternalNoisePrefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static (string NormalizedUrl, string Domain) Normalize(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return (string.Empty, string.Empty);
        }

        string trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return (trimmed.TrimEnd('/'), string.Empty);
        }

        string scheme = uri.Scheme.ToLowerInvariant();
        string domain = uri.Host.ToLowerInvariant();

        if (scheme == "file")
        {
            return (uri.AbsoluteUri.TrimEnd('/'), "local-file");
        }

        string path = uri.AbsolutePath;
        if (path.Length > 1)
        {
            path = path.TrimEnd('/');
        }
        else if (string.IsNullOrEmpty(path))
        {
            path = "/";
        }

        string filteredQuery = StripTrackingParams(uri.Query);

        var builder = new StringBuilder();
        builder.Append(scheme).Append("://").Append(domain);
        if (!uri.IsDefaultPort && uri.Port > 0)
        {
            builder.Append(':').Append(uri.Port);
        }

        builder.Append(path);
        if (!string.IsNullOrEmpty(filteredQuery))
        {
            builder.Append('?').Append(filteredQuery);
        }

        return (builder.ToString(), domain);
    }

    private static string StripTrackingParams(string query)
    {
        if (string.IsNullOrEmpty(query) || query == "?")
        {
            return string.Empty;
        }

        ReadOnlySpan<char> span = query.AsSpan();
        if (span[0] == '?')
        {
            span = span[1..];
        }

        if (span.IsEmpty)
        {
            return string.Empty;
        }

        var kept = new List<string>();
        foreach (string pair in span.ToString().Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIdx = pair.IndexOf('=');
            string rawKey = eqIdx >= 0 ? pair[..eqIdx] : pair;
            string decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            if (IsTrackingParam(decodedKey))
            {
                continue;
            }

            kept.Add(pair);
        }

        return kept.Count > 0 ? string.Join("&", kept) : string.Empty;
    }

    private static bool IsTrackingParam(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        return key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) ||
               ExactTrackingParams.Contains(key);
    }
}
