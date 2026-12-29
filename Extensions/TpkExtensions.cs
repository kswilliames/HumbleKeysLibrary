using System;
using HumbleKeys.Models;
using Playnite.SDK.Models;

namespace HumbleKeys.Extensions
{
    public static class TpkExtensions
    {
        public const string SteamGameUrlMask = @"https://store.steampowered.com/app/{0}";
        public const string SteamSearchUrlMask = @"https://store.steampowered.com/search/?term={0}";

        public static Link MakeSteamLink(string gameKey) => new Link("Steam", string.Format(SteamGameUrlMask, gameKey));

        public static Link MakeSteamLink(this Order.TpkdDict.Tpk tpk)
        {
            if (!string.IsNullOrEmpty(tpk.steam_app_id)) { return MakeSteamLink(tpk.steam_app_id); }
                
            string humanName = tpk.human_name;
            
            if (string.IsNullOrEmpty(humanName))
            {
                humanName = tpk.machine_name?.Replace("_steam", string.Empty).Replace("_choice", string.Empty);
            }

            if (string.IsNullOrEmpty(humanName)) return null;
            if (humanName.EndsWith(" Steam"))
            {
                humanName = humanName.Remove(humanName.LastIndexOf(" Steam", StringComparison.Ordinal));
            }
            if (humanName.EndsWith(" DLC"))
            {
                humanName = humanName.Remove(humanName.LastIndexOf(" DLC", StringComparison.Ordinal));
            }

            return new Link("Steam", string.Format(SteamSearchUrlMask, humanName.Replace(" ", "%2B")));
        }

        /// <summary>
        /// Playnite platform specification id for a Nintendo key, or null if unknown. "nintendo_direct" keys are
        /// Switch keys; "nintendo" keys can be for any console, which only the title names ("Runbow - Wii U").
        /// </summary>
        public static string NintendoPlatform(this Order.TpkdDict.Tpk tpk)
        {
            if (tpk.key_type == "nintendo_direct") return "nintendo_switch";
            var title = tpk.human_name ?? string.Empty;
            if (title.Contains("Wii U")) return "nintendo_wiiu";
            if (title.Contains("Nintendo 3DS")) return "nintendo_3ds";
            if (title.Contains("Nintendo Switch 2")) return "nintendo_switch2";
            if (title.Contains("Nintendo Switch")) return "nintendo_switch";
            return null;
        }

    }
}