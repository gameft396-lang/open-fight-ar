using UnityEngine;

namespace OpenFight
{
    /// <summary>v15 working free-coin store: gun skins, energy cells, special pass.</summary>
    public static class StoreState
    {
        public struct Skin
        {
            public string Name; public int Price;
            public Color Body, Body2, Accent;
            public Skin(string n,int p,Color b,Color b2,Color a){Name=n;Price=p;Body=b;Body2=b2;Accent=a;}
        }
        public static readonly Skin[] Skins =
        {
            new Skin("STEALTH BLACK",0,new Color(.075f,.078f,.085f),new Color(.16f,.165f,.175f),new Color(.32f,.26f,.18f)),
            new Skin("DESERT TAN",200,new Color(.38f,.29f,.18f),new Color(.55f,.43f,.27f),new Color(.18f,.14f,.09f)),
            new Skin("FOREST OPS",300,new Color(.08f,.18f,.10f),new Color(.14f,.30f,.16f),new Color(.45f,.36f,.18f)),
            new Skin("CYAN STRIKE",500,new Color(.05f,.07f,.09f),new Color(.09f,.13f,.17f),new Color(0f,.45f,.60f)),
            new Skin("CRIMSON",600,new Color(.24f,.03f,.04f),new Color(.45f,.06f,.08f),new Color(.08f,.08f,.09f)),
            new Skin("ROYAL GOLD",900,new Color(.42f,.28f,.05f),new Color(.85f,.60f,.10f),new Color(.12f,.09f,.04f)),
        };
        public static string PlayerName
        {
            get { var n=PlayerPrefs.GetString("of_player_name","ZOBAYER").Trim(); return string.IsNullOrEmpty(n)?"ZOBAYER":n.ToUpper(); }
            set { var n=(value??"").Trim(); if(n.Length>14)n=n.Substring(0,14); PlayerPrefs.SetString("of_player_name",string.IsNullOrEmpty(n)?"ZOBAYER":n); PlayerPrefs.Save(); }
        }
        public static int Coins => PlayerPrefs.GetInt("of_coins",0);
        public static bool Spend(int amount)
        {
            if (amount<0 || Coins<amount) return false;
            PlayerPrefs.SetInt("of_coins",Coins-amount); PlayerPrefs.Save(); return true;
        }
        public static void AddCoins(int amount)
        { PlayerPrefs.SetInt("of_coins",Coins+Mathf.Max(0,amount)); PlayerPrefs.Save(); }

        public static int EquippedSkin => Mathf.Clamp(PlayerPrefs.GetInt("of_skin_equipped",0),0,Skins.Length-1);
        public static bool OwnsSkin(int i)=> i==0 || (PlayerPrefs.GetInt("of_skins_owned",1)&(1<<i))!=0;
        public static bool BuyOrEquipSkin(int i)
        {
            if(i<0||i>=Skins.Length) return false;
            if(!OwnsSkin(i))
            {
                if(!Spend(Skins[i].Price)) return false;
                PlayerPrefs.SetInt("of_skins_owned",PlayerPrefs.GetInt("of_skins_owned",1)|(1<<i));
            }
            PlayerPrefs.SetInt("of_skin_equipped",i); PlayerPrefs.Save(); return true;
        }

        public static int EnergyCells => Mathf.Max(0,PlayerPrefs.GetInt("of_energy_cells",0));
        public static bool BuyEnergy(int count,int price)
        {
            if(!Spend(price)) return false;
            PlayerPrefs.SetInt("of_energy_cells",EnergyCells+count); PlayerPrefs.Save(); return true;
        }
        /// <summary>Consumes one cell for +100 HP in the next Solo match.</summary>
        public static int ConsumeEnergyBonus()
        {
            if(EnergyCells<=0) return 0;
            PlayerPrefs.SetInt("of_energy_cells",EnergyCells-1); PlayerPrefs.Save(); return 100;
        }

        public static bool HasPass => PlayerPrefs.GetInt("of_special_pass",0)==1;
        public static bool BuyPass()
        {
            if(HasPass) return true;
            if(!Spend(800)) return false;
            PlayerPrefs.SetInt("of_special_pass",1); PlayerPrefs.Save(); return true;
        }
        public static readonly int[] PassKillGoals={10,25,50,100};
        public static readonly int[] PassRewards={100,200,400,800};
        public static int PassClaimed => Mathf.Clamp(PlayerPrefs.GetInt("of_pass_claimed",0),0,PassKillGoals.Length);
        public static bool CanClaimPassReward =>
            HasPass && PassClaimed<PassKillGoals.Length &&
            PlayerPrefs.GetInt("of_total_kills",0)>=PassKillGoals[PassClaimed];
        public static int ClaimPassReward()
        {
            if(!CanClaimPassReward) return 0;
            int reward=PassRewards[PassClaimed];
            PlayerPrefs.SetInt("of_pass_claimed",PassClaimed+1); PlayerPrefs.Save();
            AddCoins(reward); return reward;
        }
        public static int PassHpBonus => HasPass ? 50 : 0;
        public static int CoinMultiplier => HasPass ? 2 : 1;
    }
}
