using System.Windows.Media;

namespace maximApp
{
    public partial class ColorPickerWindow
    {
        // 新增：根據 Color 嚴格比對 PantoneMap，找到對應 Pantone 名稱
        public static bool TryFindPantoneByColor(Color color, out string pantoneName)
        {
            foreach (var kvp in PantoneMap)
            {
                if (kvp.Value.R == color.R && kvp.Value.G == color.G && kvp.Value.B == color.B)
                {
                    pantoneName = kvp.Key;
                    return true;
                }
            }
            pantoneName = string.Empty;
            return false;
        }
    }
}