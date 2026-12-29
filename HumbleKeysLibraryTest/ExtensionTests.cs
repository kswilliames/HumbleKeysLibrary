using HumbleKeys;
using HumbleKeys.Extensions;
using HumbleKeys.Models;
using NSubstitute;
using NUnit.Framework;
using Playnite.SDK;

namespace HumbleKeysLibraryTest
{
    [TestFixture]
    public class ExtensionTests
    {
        [TestCase]
        public void EmptyTpk()
        {
            var tpk = new Order.TpkdDict.Tpk();
            var link = tpk.MakeSteamLink();
            Assert.That(link, Is.Null);
        }

        [TestCase]
        public void EmptyHumanNameCreatesValidSteamLinkViaMachineName()
        {
            var tpk = new Order.TpkdDict.Tpk {machine_name = "flowersanddeities_choice_steam", human_name = string.Empty};
            var link = tpk.MakeSteamLink();
            Assert.That(link, Is.Not.Null);
            Assert.That(link.Url, Is.EqualTo(string.Format(TpkExtensions.SteamSearchUrlMask, "flowersanddeities")));
        }
        
        [TestCase]
        public void HumanNameCreatesValidSteamLinkViaHumanName()
        {
            var tpk = new Order.TpkdDict.Tpk {machine_name = "flowersanddeities_choice_steam", human_name = "Flowers and Deities"};
            var link = tpk.MakeSteamLink();
            Assert.That(link, Is.Not.Null);
            Assert.That(link.Url, Is.EqualTo(string.Format(TpkExtensions.SteamSearchUrlMask, "Flowers%2Band%2BDeities")));
        }
        
        [TestCase]
        public void HumanNameDLCCreatesValidSteamLinkViaHumanName()
        {
            var tpk = new Order.TpkdDict.Tpk {machine_name = "flowersanddeities_choice_steam", human_name = "Flowers and Deities DLC"};
            var link = tpk.MakeSteamLink();
            Assert.That(link, Is.Not.Null);
            Assert.That(link.Url, Is.EqualTo(string.Format(TpkExtensions.SteamSearchUrlMask, "Flowers%2Band%2BDeities")));
        }
        
        [TestCase]
        public void HumanNameSteamCreatesValidSteamLinkViaHumanName()
        {
            var tpk = new Order.TpkdDict.Tpk {machine_name = "flowersanddeities_choice_steam", human_name = "Flowers and Deities Steam"};
            var link = tpk.MakeSteamLink();
            Assert.That(link, Is.Not.Null);
            Assert.That(link.Url, Is.EqualTo(string.Format(TpkExtensions.SteamSearchUrlMask, "Flowers%2Band%2BDeities")));
        }

        [TestCase]
        public void AppIdCreatesValidSteamLink()
        {
            var tpk = new Order.TpkdDict.Tpk {steam_app_id = "3816000", machine_name = "flowersanddeities_choice_steam", human_name = "Flowers and Deities"};
            var link = tpk.MakeSteamLink();
            Assert.That(link, Is.Not.Null);
            Assert.That(link.Url, Is.EqualTo(string.Format(TpkExtensions.SteamGameUrlMask, "3816000")));
        }

        [TestCase("Runbow - Wii U", "nintendo_wiiu")]
        [TestCase("Shantae and the Pirate's Curse - Nintendo 3DS", "nintendo_3ds")]
        [TestCase("Retro City Rampage: Nintendo 3DS Theme", "nintendo_3ds")]
        [TestCase("Super Street Fighter IV: 3D Edition - Nintendo 3DS", "nintendo_3ds")]
        [TestCase("Some Game - Nintendo Switch", "nintendo_switch")]
        [TestCase("Some Game - Nintendo Switch 2", "nintendo_switch2")]
        public void NintendoKeyPlatformComesFromTitle(string title, string expected)
        {
            var tpk = new Order.TpkdDict.Tpk {key_type = "nintendo", human_name = title};
            Assert.That(tpk.NintendoPlatform(), Is.EqualTo(expected));
        }

        [TestCase("Some Game")]
        [TestCase("")]
        [TestCase(null)]
        public void NintendoKeyWithoutConsoleInTitleHasNoPlatform(string title)
        {
            var tpk = new Order.TpkdDict.Tpk {key_type = "nintendo", human_name = title};
            Assert.That(tpk.NintendoPlatform(), Is.Null);
        }

        [TestCase]
        public void NintendoDirectKeyIsSwitch()
        {
            var tpk = new Order.TpkdDict.Tpk {key_type = "nintendo_direct", human_name = "Some Game"};
            Assert.That(tpk.NintendoPlatform(), Is.EqualTo("nintendo_switch"));
        }

        [TestCase("nintendo", "Nintendo")]
        [TestCase("gog_keyless", "GOG")]
        public void RedesignedLibraryKeyTypesAreImported(string keyType, string source)
        {
            var whitelist = new HumbleKeysLibrarySettings().keyTypeWhitelist;
            Assert.That(whitelist.ContainsKey(keyType), Is.True);
            Assert.That(whitelist[keyType].SourceName, Is.EqualTo(source));
        }
    }
}