using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenFight.Menu
{
    /// <summary>v10: English is the DEFAULT game language; Bangla is a
    /// Settings option. One-time migration forces English on first v10 run
    /// (owner direction), after that the player's choice is respected.</summary>
    public static class Localization
    {
        public static event Action OnLanguageChanged;
        private static bool _migrated;
        public static string Lang
        {
            get
            {
                if (!_migrated)
                {
                    _migrated = true;
                    if (PlayerPrefs.GetInt("of_lang_v10", 0) != 1)
                    {
                        PlayerPrefs.SetString("of_lang", "en");
                        PlayerPrefs.SetInt("of_lang_v10", 1);
                        PlayerPrefs.Save();
                    }
                }
                return PlayerPrefs.GetString("of_lang", "en");
            }
        }
        public static bool IsBangla => Lang == "bn";

        public static void SetLanguage(string lang)
        {
            PlayerPrefs.SetString("of_lang", lang == "en" ? "en" : "bn");
            PlayerPrefs.Save();
            OnLanguageChanged?.Invoke();
        }

        private static readonly Dictionary<string, (string bn, string en)> Table =
            new Dictionary<string, (string, string)>
        {
            ["play"] = ("খেলুন", "PLAY"),
            ["solo"] = ("একা খেলুন (ড্রোন)", "SOLO DRONES"),
            ["ffa"] = ("সবাই বনাম সবাই", "FREE FOR ALL"),
            ["teams"] = ("দল বনাম দল", "TEAMS 3v3"),
            ["gunsmith"] = ("গানস্মিথ", "GUNSMITH"),
            ["settings"] = ("সেটিংস", "SETTINGS"),
            ["about"] = ("সম্পর্কে", "ABOUT"),
            ["back"] = ("ফিরে যান", "BACK"),
            ["language"] = ("ভাষা", "LANGUAGE"),
            ["quality"] = ("গ্রাফিক্স মান", "GRAPHICS QUALITY"),
            ["low"] = ("কম", "LOW"), ["medium"] = ("মাঝারি", "MEDIUM"), ["high"] = ("বেশি", "HIGH"),
            ["sound"] = ("শব্দ", "SOUND"), ["music"] = ("গান", "MUSIC"),
            ["sensitivity"] = ("ঘোরানোর গতি", "AIM SENSITIVITY"),
            ["vibration"] = ("কাঁপন", "VIBRATION"),
            ["damage"] = ("ক্ষতি", "DAMAGE"), ["fire_rate"] = ("গুলির গতি", "FIRE RATE"),
            ["range"] = ("দূরত্ব", "RANGE"), ["magazine"] = ("ম্যাগাজিন", "MAGAZINE"),
            ["equip"] = ("ব্যবহার করুন", "EQUIP"), ["equipped"] = ("ব্যবহার হচ্ছে", "EQUIPPED"),
            ["locked"] = ("লক করা", "LOCKED"),
            ["room_code"] = ("রুম কোড", "ROOM CODE"),
            ["create_room"] = ("রুম বানান", "CREATE ROOM"),
            ["join_room"] = ("রুমে ঢুকুন", "JOIN ROOM"),
            ["coming"] = ("শীঘ্রই আসছে", "COMING SOON"),
            ["auto_update"] = ("অটো আপডেট", "AUTO UPDATE"),
            ["check_update"] = ("আপডেট দেখুন", "CHECK FOR UPDATE"),
        };

        public static string T(string key) =>
            Table.TryGetValue(key, out var v) ? (IsBangla ? v.bn : v.en) : key;
    }
}
