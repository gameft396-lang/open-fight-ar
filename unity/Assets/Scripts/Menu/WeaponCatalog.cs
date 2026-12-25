using System.Collections.Generic;
using UnityEngine;

namespace OpenFight.Menu
{
    /// <summary>Sector 4: 23 weapons (same data as native game_spec.json) + 9 attachment slots.</summary>
    public class WeaponDef
    {
        public string Id, Name, Category, FireMode, AccentHex;
        public int Damage, Rpm, MagSize, UnlockTier;
        public float RangeMeters;
        public Color Accent { get { ColorUtility.TryParseHtmlString(AccentHex, out var c); return c; } }
    }

    public static class WeaponCatalog
    {
        public static readonly string[] Slots =
            { "optic", "muzzle", "barrel", "underbarrel", "magazine", "stock", "grip", "laser", "perk" };

        public static readonly List<WeaponDef> All = new List<WeaponDef>
        {
            W("pistol_spark","Spark-9","pistol",72,360,12,28,"semi",1,"#38BDF8"),
            W("pistol_viper","Viper Pulse","pistol",54,620,18,24,"auto",4,"#22D3EE"),
            W("pistol_magnum","Cobalt .44","pistol",145,140,6,36,"semi",9,"#FACC15"),
            W("pistol_triad","Triad Burst","pistol",48,540,15,26,"burst",14,"#A78BFA"),
            W("pistol_ion","Ion Sting","pistol",92,270,10,32,"semi",19,"#34D399"),
            W("smg_kestrel","Kestrel SMG","smg",44,780,30,26,"auto",2,"#38BDF8"),
            W("smg_vector","Razor-V","smg",38,960,32,22,"auto",7,"#2DD4BF"),
            W("smg_helix","Helix PDW","smg",49,700,40,28,"auto",13,"#60A5FA"),
            W("smg_mirage","Mirage-X","smg",52,740,28,30,"auto",22,"#F472B6"),
            W("rifle_vanguard","Vanguard M4","rifle",62,660,30,44,"auto",1,"#38BDF8"),
            W("rifle_tempest","Tempest-47","rifle",78,560,28,46,"auto",6,"#FB923C"),
            W("rifle_phantom","Spectre Bullpup","rifle",58,720,32,42,"auto",11,"#A78BFA"),
            W("rifle_aurora","Aurora Pulse","rifle",52,690,27,50,"burst",16,"#22D3EE"),
            W("rifle_scarab","Scarab-H","rifle",88,490,20,54,"auto",21,"#FBBF24"),
            W("rifle_dmr_lynx","Lynx DMR","rifle",132,240,14,68,"semi",26,"#34D399"),
            W("rifle_dmr_falcon","Falcon Scout","rifle",155,190,10,75,"semi",32,"#60A5FA"),
            W("rifle_sniper_longbow","Longbow Rail","rifle",310,55,5,95,"bolt",38,"#F43F5E"),
            W("rifle_caracal","Caracal AR","rifle",68,640,30,48,"auto",50,"#FACC15"),
            W("shotgun_breacher","Breacher-12","shotgun",36,95,6,14,"pump",3,"#FB923C"),
            W("shotgun_striker","Auto-Sweep","shotgun",28,210,10,13,"auto",15,"#EF4444"),
            W("shotgun_slug","Goliath Slug","shotgun",220,85,4,24,"pump",28,"#FACC15"),
            W("heavy_mammoth","Mammoth LMG","heavy",66,620,75,52,"auto",24,"#F97316"),
            W("heavy_havoc","Havoc Launcher","heavy",360,42,2,60,"launcher",42,"#EF4444"),
        };

        private static WeaponDef W(string id,string n,string cat,int dmg,int rpm,int mag,float rng,string mode,int tier,string hex)
            => new WeaponDef{Id=id,Name=n,Category=cat,Damage=dmg,Rpm=rpm,MagSize=mag,RangeMeters=rng,FireMode=mode,UnlockTier=tier,AccentHex=hex};

        public static string EquippedId
        {
            get => PlayerPrefs.GetString("of_weapon", "rifle_vanguard");
            set { PlayerPrefs.SetString("of_weapon", value); PlayerPrefs.Save(); }
        }
        public static WeaponDef Equipped => All.Find(w => w.Id == EquippedId) ?? All[9];

        // ---- v22 real attachments (per weapon, saved) ----
        public static readonly string[] AttachmentSlots =
            { "optic", "suppressor", "grip", "magazine" };
        public static bool HasAttachment(WeaponDef w, string slot) =>
            w != null && PlayerPrefs.GetInt("of_att_" + w.Id + "_" + slot, 0) == 1;
        public static bool ToggleAttachment(WeaponDef w, string slot)
        {
            bool on = !HasAttachment(w, slot);
            PlayerPrefs.SetInt("of_att_" + w.Id + "_" + slot, on ? 1 : 0);
            PlayerPrefs.Save();
            return on;
        }
        public static string AttachmentSignature(WeaponDef w)
        {
            string s = "";
            foreach (var slot in AttachmentSlots) s += HasAttachment(w, slot) ? "1" : "0";
            return s;
        }
        /// Extended magazine: +50% rounds (rounded up).
        public static int EffectiveMag(WeaponDef w) =>
            HasAttachment(w, "magazine")
                ? w.MagSize + Mathf.CeilToInt(w.MagSize * 0.5f) : w.MagSize;
        /// Optic: deeper AIM zoom.
        public static float AimFov(WeaponDef w) =>
            HasAttachment(w, "optic") ? 33f : 42f;
        /// Vertical grip: 40% less recoil kick.
        public static float RecoilFactor(WeaponDef w) =>
            HasAttachment(w, "grip") ? 0.6f : 1f;
        public static bool Suppressed(WeaponDef w) => HasAttachment(w, "suppressor");
    }
}
