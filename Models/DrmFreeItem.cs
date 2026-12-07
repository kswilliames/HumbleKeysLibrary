using System.Collections.Generic;

namespace HumbleKeys.Models
{
    /// <summary>
    /// One DRM-free download entitlement on the Purchased tab of Humble's redesigned library.
    /// Read-only: the plugin lists it in Playnite and never fetches download links.
    /// </summary>
    public class DrmFreeItem
    {
        /// <summary>The content entitlement id, also used in /home/library/content/&lt;id&gt;.</summary>
        public string Id;
        public string Title;
        /// <summary>The bundle or store purchase it came from (the result's subTitle).</summary>
        public string Bundle;
        /// <summary>Humble's download platforms, lower case: windows, mac, linux, android, ebook, audio, video, ...</summary>
        public List<string> Platforms = new List<string>();
    }
}
