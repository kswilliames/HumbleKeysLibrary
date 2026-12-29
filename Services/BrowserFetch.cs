using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace HumbleKeys.Services
{
    /// <summary>
    /// Sends requests from inside a page the web view has open, with the page's own fetch(), so they go out from the
    /// browser the user signed in with, with its cookies and headers. Humble's firewall turns away the same requests
    /// from a plain HTTP client. The view must have JavaScript enabled and be on a www.humblebundle.com page.
    /// </summary>
    internal class BrowserFetch
    {
        internal class Response
        {
            public int Status;
            public string Text;
            public bool IsSuccess => Status >= 200 && Status < 300;
        }

        private class RawResponse
        {
            public int s { get; set; }
            public string t { get; set; }
        }

        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly IWebView webView;
        private readonly TimeSpan timeout;
        private int counter;

        public BrowserFetch(IWebView webView, TimeSpan? timeout = null)
        {
            this.webView = webView;
            this.timeout = timeout ?? TimeSpan.FromSeconds(60);
        }

        public Response Get(string url, string accept = "text/html")
        {
            return Send("GET", url, new Dictionary<string, string> { ["Accept"] = accept }, null);
        }

        /// <summary>A multipart POST; the fields are sent in the order given.</summary>
        public Response PostForm(string url, IList<KeyValuePair<string, string>> fields, IDictionary<string, string> headers)
        {
            return Send("POST", url, headers, fields);
        }

        private Response Send(string method, string url, IDictionary<string, string> headers, IList<KeyValuePair<string, string>> fields)
        {
            var slot = "__playniteFetch" + Interlocked.Increment(ref counter);
            var body = fields == null
                ? "undefined"
                : "(function(){var f=new FormData();" +
                  string.Concat(fields.Select(a => $"f.append({Js(a.Key)},{Js(a.Value)});")) +
                  "return f;})()";
            var script =
                "(function(){" +
                $"window[{Js(slot)}]=null;" +
                $"fetch({Js(url)},{{method:{Js(method)},credentials:'include',headers:{Serialization.ToJson(headers ?? new Dictionary<string, string>())},body:{body}}})" +
                $".then(function(r){{return r.text().then(function(t){{window[{Js(slot)}]=JSON.stringify({{s:r.status,t:t}});}});}})" +
                $".catch(function(e){{window[{Js(slot)}]=JSON.stringify({{s:0,t:String(e)}});}});" +
                "return 1;})()";

            var started = Evaluate(script);
            if (started == null)
            {
                return new Response { Status = 0, Text = "The page did not run the request." };
            }

            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(200);
                var done = Evaluate($"(function(){{var v=window[{Js(slot)}];if(v!==null){{delete window[{Js(slot)}];}}return v;}})()");
                if (done is string json && Serialization.TryFromJson<RawResponse>(json, out var raw) && raw != null)
                {
                    return new Response { Status = raw.s, Text = raw.t ?? string.Empty };
                }
            }

            logger.Warn($"Request to {url} timed out in the web view.");
            return new Response { Status = 0, Text = "Timed out." };
        }

        private object Evaluate(string script)
        {
            try
            {
                var result = webView.EvaluateScriptAsync(script).GetAwaiter().GetResult();
                if (result?.Success == true)
                {
                    return result.Result;
                }

                logger.Debug($"Web view script failed: {result?.Message}");
            }
            catch (Exception e)
            {
                logger.Debug($"Web view script failed: {e.Message}");
            }

            return null;
        }

        private static string Js(string value)
        {
            return Serialization.ToJson(value ?? string.Empty);
        }
    }
}
