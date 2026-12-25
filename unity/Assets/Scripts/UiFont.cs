using UnityEngine;
namespace OpenFight
{
    /// <summary>
    /// v10 typography: English UI uses a bold condensed display font
    /// (Noto Sans Display Condensed ExtraBold, OFL) for a gaming look;
    /// Bangla UI uses Noto Sans Bengali. Default language is English.
    /// </summary>
    public static class UiFont
    {
        private static Font _display;
        private static Font _bengali;

        public static Font Display()
        {
            if (_display == null)
                _display = Resources.Load<Font>("Fonts/OpenFightDisplay");
            return _display != null ? _display : Bengali();
        }

        public static Font Bengali()
        {
            if (_bengali == null)
            {
                _bengali = Resources.Load<Font>("Fonts/NotoSansBengali");
                if (_bengali == null)
                    _bengali = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            return _bengali;
        }

        public static Font Get()
        {
            // PlayerPrefs directly to avoid a namespace cycle.
            return PlayerPrefs.GetString("of_lang", "en") == "bn" ? Bengali() : Display();
        }
    }
}
