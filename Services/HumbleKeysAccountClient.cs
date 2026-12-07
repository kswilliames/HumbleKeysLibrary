using HumbleKeys.Models;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HumbleKeys.Services
{
    /// <summary>
    /// Talks to Humble's redesigned site (2026): Ory Kratos login on auth.humblebundle.com, session check at
    /// /api/auth/session-status, and library data from the Purchased tab of /home/library. That tab loads through
    /// the Next.js server action "filterUserLibrary" (a multipart POST), which lists every content entitlement
    /// with its keys. The old JSON APIs (/api/v1/order, /api/v1/orders, /api/v1/user/order) are gone.
    /// </summary>
    public class HumbleKeysAccountClient : IDisposable
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly IWebView webView;
        private const string loginUrl = @"https://auth.humblebundle.com/self-service/login/browser?return_to=https%3A%2F%2Fwww.humblebundle.com%2Fhome%2Flibrary";
        private const string siteUrl = @"https://www.humblebundle.com";
        private const string libraryUrl = @"https://www.humblebundle.com/home/library";
        private const string groupUrlPrefix = @"https://www.humblebundle.com/home/library/group/";
        public const string ContentUrlPrefix = @"https://www.humblebundle.com/home/library/content/";
        private static readonly Regex GroupIdRegex = new Regex("^[A-Za-z0-9-]+$", RegexOptions.Compiled);
        private const string sessionStatusUrl = @"https://www.humblebundle.com/api/auth/session-status";
        private const string loginRedirectMarker = "self-service/login/browser";
        // Action id seen 2026-11-28. The id is looked up again in the page's scripts on every import, since a
        // site update can change it.
        private const string fallbackFilterActionId = "6079bbb226aa7e8fee3b907cb491f8919534afb7d2";
        private const int pageSize = 200;
        private const int maxPages = 200;
        private static readonly Regex ChunkRegex = new Regex(@"/_next/static/chunks/[A-Za-z0-9_\-.~]+\.js", RegexOptions.Compiled);
        private static readonly Regex FilterActionRegex = new Regex(@"createServerReference\)\(""([0-9a-f]{40,44})""[^)]{0,120}""filterUserLibrary""", RegexOptions.Compiled);
        private static readonly string debugPath = Path.Combine(Path.GetTempPath(), "HumbleKeysDebug");

        public HumbleKeysAccountClient(IWebView webView) { this.webView = webView; }

        // Kept for the plugin's constructor call; the old order cache does not apply to the new site.
        public HumbleKeysAccountClient(IWebView webView, IHumbleKeysAccountClientSettings clientSettings) : this(webView) { }

        public void Login()
        {
            webView.LoadingChanged += (s, e) =>
            {
                // Keep this handler synchronous: awaiting the web view from here deadlocks Playnite.
                var address = webView.GetCurrentAddress() ?? string.Empty;
                if (!e.IsLoading && address.StartsWith(libraryUrl, StringComparison.OrdinalIgnoreCase))
                {
                    webView.Close();
                }
            };

            webView.DeleteDomainCookies(".humblebundle.com");
            webView.DeleteDomainCookies("www.humblebundle.com");
            webView.DeleteDomainCookies("auth.humblebundle.com");
            webView.Navigate(loginUrl);
            webView.OpenDialog();
        }

        public bool GetIsUserLoggedIn()
        {
            webView.NavigateAndWait(sessionStatusUrl);
            var status = webView.GetPageText() ?? string.Empty;
            if (!status.Contains("\"status\""))
            {
                WriteDebug("session-status.txt", status);
                logger.Warn("Humble session check returned an unexpected response.");
                return false;
            }
            return status.Contains("\"authenticated\"");
        }

        /// <summary>
        /// Every purchase on the Purchased tab, one Order per product (bundle, Choice month, store purchase).
        /// </summary>
        internal List<Order> GetLibraryOrders(bool includeChoiceMonths, CancellationToken cancellationToken = default) =>
            GetLibrary(includeChoiceMonths, false, null, cancellationToken).Orders;

        /// <summary>What one import read from the Purchased tab.</summary>
        internal class LibrarySnapshot
        {
            public List<Order> Orders = new List<Order>();
            /// <summary>DRM-free downloads with their platforms; empty unless asked for.</summary>
            public List<DrmFreeItem> DrmFree = new List<DrmFreeItem>();
        }

        /// <summary>
        /// Every purchase on the Purchased tab, one Order per product (bundle, Choice month, store purchase), and,
        /// when includeDrmFree is set, every DRM-free download with its platforms. Platforms come from each item's
        /// content page, read one at a time (Humble throttles parallel page loads) and kept in platformCache by
        /// entitlement id, so later imports only read pages for new purchases.
        /// </summary>
        internal LibrarySnapshot GetLibrary(bool includeChoiceMonths, bool includeDrmFree,
            IDictionary<string, List<string>> platformCache, CancellationToken cancellationToken = default)
        {
            var snapshot = new LibrarySnapshot();
            webView.NavigateAndWait(libraryUrl);
            var source = webView.GetPageSource() ?? string.Empty;
            if (source.Contains(loginRedirectMarker) || (webView.GetCurrentAddress() ?? string.Empty).Contains(loginRedirectMarker))
                throw new Exception("User is not authenticated.");

            // Requests go out from the library page itself: Humble's firewall blocks them from a plain HTTP client.
            var fetch = new BrowserFetch(webView);

            var now = DateTime.UtcNow;
            var results = new List<JObject>();
            var groupOrders = new List<Order>();
            {
                var actionId = FindFilterActionId(fetch, source);
                var totalPages = 1;
                for (var page = 1; page <= totalPages && page <= maxPages; page++)
                {
                    if (cancellationToken.IsCancellationRequested) break;
                    var rsc = PostFilter(fetch, actionId, page);
                    if (!HumbleLibraryParser.TryParseLibraryPage(rsc, out var pageResults, out totalPages))
                    {
                        WriteDebug($"purchased-page-{page}.txt", RedactKeys(rsc));
                        if (page == 1 && !GetIsUserLoggedIn()) throw new Exception("User is not authenticated.");
                        throw new Exception($"Humble's library list could not be read (page {page}). Response saved to {debugPath}");
                    }
                    results.AddRange(pageResults);
                    if (page < totalPages) Thread.Sleep(500);
                }

                if (includeChoiceMonths)
                {
                    foreach (var group in HumbleLibraryParser.EntitlementGroups(results))
                    {
                        if (cancellationToken.IsCancellationRequested) break;
                        Thread.Sleep(500);
                        var order = GetGroupOrder(fetch, (string)group["id"], now);
                        if (order != null) groupOrders.Add(order);
                    }
                }

                if (includeDrmFree)
                {
                    snapshot.DrmFree = HumbleLibraryParser.DrmFreeItems(results);
                    var read = 0;
                    foreach (var item in snapshot.DrmFree)
                    {
                        if (platformCache != null && platformCache.TryGetValue(item.Id, out var cached) && cached != null)
                        {
                            item.Platforms = cached;
                            continue;
                        }
                        if (cancellationToken.IsCancellationRequested) break;
                        if (read++ > 0) Thread.Sleep(500);
                        var platforms = GetContentPlatforms(fetch, item.Id);
                        if (platforms == null) continue;
                        item.Platforms = platforms;
                        if (platformCache != null) platformCache[item.Id] = platforms;
                    }
                    logger.Info($"Humble library lists {snapshot.DrmFree.Count} DRM-free items; read {read} content pages");
                }
            }
            logger.Info($"Humble library lists {results.Count} items");

            var orders = HumbleLibraryParser.OrdersFromLibraryResults(results, now);
            orders.AddRange(groupOrders);
            if (!includeChoiceMonths)
            {
                orders = orders.Where(o => o.product.category != HumbleLibraryParser.SubscriptionCategory).ToList();
            }
            snapshot.Orders = orders;
            return snapshot;
        }

        /// <summary>
        /// A Choice month with picks left: its games, picked or not, from /home/library/group/&lt;id&gt;.
        /// A page that can't be read is logged and skipped, so the rest of the library still imports.
        /// </summary>
        static Order GetGroupOrder(BrowserFetch fetch, string groupId, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(groupId) || !GroupIdRegex.IsMatch(groupId)) return null;
            var response = fetch.Get(groupUrlPrefix + groupId);
            if (response.IsSuccess && HumbleLibraryParser.TryParseGroupPage(response.Text, out var item))
            {
                return HumbleLibraryParser.OrderFromGroupPage(item, nowUtc);
            }
            logger.Warn($"Humble Choice month {groupId} could not be read (HTTP {response.Status}); skipped. Response saved to {debugPath}");
            WriteDebug($"group-{groupId}.txt", RedactKeys(response.Text));
            return null;
        }

        /// <summary>
        /// The download platforms of one DRM-free item, from /home/library/content/&lt;id&gt;. Only the platform
        /// names are read; download links are not. Returns null (and logs) when the page can't be read.
        /// </summary>
        static List<string> GetContentPlatforms(BrowserFetch fetch, string contentId)
        {
            if (string.IsNullOrEmpty(contentId) || !GroupIdRegex.IsMatch(contentId)) return null;
            var response = fetch.Get(ContentUrlPrefix + contentId);
            var platforms = response.IsSuccess ? HumbleLibraryParser.PlatformsFromContentPage(response.Text) : null;
            if (platforms == null) logger.Warn($"Humble DRM-free item {contentId} could not be read (HTTP {response.Status}); skipped");
            return platforms;
        }

        static string FindFilterActionId(BrowserFetch fetch, string pageSource)
        {
            foreach (var chunk in ChunkRegex.Matches(pageSource).Cast<Match>().Select(m => m.Value).Distinct())
            {
                var response = fetch.Get(siteUrl + chunk, "*/*");
                var m = response.IsSuccess ? FilterActionRegex.Match(response.Text) : Match.Empty;
                if (m.Success) return m.Groups[1].Value;
            }
            logger.Warn("filterUserLibrary action id not found in Humble's scripts; using the last known id");
            return fallbackFilterActionId;
        }

        /// <summary>
        /// One Purchased-tab page. The body is React's reply encoding of (previousState, formData): the form fields
        /// carry the "_1_" prefix of the FormData reference "$K1", and the root field "0" must come last, because
        /// the server resolves "$K1" as soon as it reads the root.
        /// </summary>
        static string PostFilter(BrowserFetch fetch, string actionId, int page)
        {
            var fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("_1_requestId", "1"),
                new KeyValuePair<string, string>("_1_query", ""),
                new KeyValuePair<string, string>("_1_sort", "mostRecent"),
                new KeyValuePair<string, string>("_1_cursor", (pageSize * page).ToString()),
                new KeyValuePair<string, string>("_1_page", page.ToString()),
                new KeyValuePair<string, string>("_1_limit", pageSize.ToString()),
                new KeyValuePair<string, string>("_1_hideRevealed", "false"),
                new KeyValuePair<string, string>("_1_hideExpired", "false"),
                new KeyValuePair<string, string>("_1_dateExpires", ""),
                new KeyValuePair<string, string>("0", "[{\"results\":[],\"pagination\":{\"page\":1,\"totalPages\":1,\"totalDocs\":0},\"success\":true},\"$K1\"]"),
            };
            var response = fetch.PostForm(libraryUrl, fields, new Dictionary<string, string>
            {
                ["Next-Action"] = actionId,
                ["Accept"] = "text/x-component",
            });
            if (!response.IsSuccess) logger.Warn($"Humble library page {page}: HTTP {response.Status}");
            return response.Text;
        }

        // Plain JSON ("keyFormatted":"...") and JSON inside a page's script strings (\"keyFormatted\":\"...\").
        static string RedactKeys(string s) =>
            s == null ? string.Empty : Regex.Replace(
                Regex.Replace(s, @"""keyFormatted"":""(?:[^""\\]|\\.)*""", @"""keyFormatted"":""<redacted>"""),
                @"\\""keyFormatted\\"":\\""[^""\\]*\\""", @"\""keyFormatted\"":\""<redacted>\""");

        static void WriteDebug(string name, string content)
        {
            try
            {
                Directory.CreateDirectory(debugPath);
                File.WriteAllText(Path.Combine(debugPath, name), content ?? string.Empty);
            }
            catch (Exception e) { logger.Warn(e, "Unable to write Humble Keys debug file"); }
        }

        public void Dispose()
        {
            webView?.Dispose();
        }
    }
}
