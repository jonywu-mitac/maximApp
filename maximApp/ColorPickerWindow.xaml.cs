using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace maximApp
{
    public partial class ColorPickerWindow : Window
    {
        public Color SelectedColor { get; private set; } = Colors.Black;
        public string SelectedPantone { get; private set; } = string.Empty;

        // 一小段示範性的 Pantone -> RGB 映射（實際應用請補齊完整對照）
        private static readonly Dictionary<string, Color> PantoneMap = new()
        {
            ["PANTONE 185 C"] = Color.FromRgb(200, 16, 46),
            ["PANTONE 186 C"] = Color.FromRgb(200, 16, 46),
            ["PANTONE 286 C"] = Color.FromRgb(0, 56, 168),
            ["PANTONE 300 C"] = Color.FromRgb(0, 101, 189),
            ["PANTONE 347 C"] = Color.FromRgb(0, 166, 81),
            ["PANTONE 210 C"] = Color.FromRgb(209, 63, 113),
            ["PANTONE 211 C"] = Color.FromRgb(204, 56, 108),
            ["PANTONE 212 C"] = Color.FromRgb(195, 40, 95),
            ["PANTONE 213 C"] = Color.FromRgb(176, 23, 76),
            ["PANTONE 215 C"] = Color.FromRgb(140, 17, 62)
        };

        // 調色盤位圖資料
        private byte[] _palettePixels = Array.Empty<byte>();
        private int _palW = 256;
        private int _palH = 256;

        // 調色盤拖曳狀態
        private bool _isPaletteDragging = false;

        // 新增：記錄目前是否為來自 Pantone 清單或有效 Pantone 輸入的選取
        private bool _isPantoneSelected = false;

        public ColorPickerWindow(Color initialColor, string initialPantone)
        {
            InitializeComponent();

            // 初始化欄位
            SetColorFields(initialColor);
            // 只將 core 顯示在 DlgPantone（例如 "215"）
            DlgPantone.Text = ExtractPantoneCore(initialPantone ?? string.Empty);
            UpdatePreview(initialColor);

            // 綁定簡單事件：輸入任一欄位後同步 preview
            DlgR.LostFocus += DlgRgb_LostFocus;
            DlgG.LostFocus += DlgRgb_LostFocus;
            DlgB.LostFocus += DlgRgb_LostFocus;

            DlgC.LostFocus += DlgCmyk_LostFocus;
            DlgM.LostFocus += DlgCmyk_LostFocus;
            DlgY.LostFocus += DlgCmyk_LostFocus;
            DlgK.LostFocus += DlgCmyk_LostFocus;

            DlgPantone.LostFocus += DlgPantone_LostFocus;
            DlgPantone.KeyDown += DlgPantone_KeyDown; // 改成按 Enter 時觸發搜尋/高亮

            PantoneListBox.SelectionChanged += PantoneListBox_SelectionChanged;

            Loaded += ColorPickerWindow_Loaded;
        }

        private void ColorPickerWindow_Loaded(object? sender, RoutedEventArgs e)
        {
            GeneratePalette();

            // 初始化 Pantone 清單來源（排序後顯示），改為 PantoneItem 物件
            PantoneListBox.ItemsSource = PantoneMap
                .Select(kvp => new PantoneItem(kvp.Key, kvp.Value))
                .OrderBy(p => p.Name)
                .ToList();
        }

        // 當使用者在 DlgPantone 按下 Enter
        private void DlgPantone_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                // 先做高亮（不 filter），再觸發 LostFocus 的映射行為（會同步預覽）
                HighlightPantoneByCore(DlgPantone.Text ?? string.Empty);
                DlgPantone_LostFocus(sender, new RoutedEventArgs()); // 修正：傳入 RoutedEventArgs
                e.Handled = true;
            }
        }

        // 共用：依 core 在 ListBox 中高亮（不 filter 其他項目），並捲動到可見
        private void HighlightPantoneByCore(string coreText)
        {
            var core = ExtractPantoneCore(coreText).ToUpperInvariant();
            if (string.IsNullOrEmpty(core))
            {
                PantoneListBox.SelectedItem = null;
                return;
            }

            if (PantoneListBox.ItemsSource is IEnumerable<PantoneItem> items)
            {
                var match = items.FirstOrDefault(p => ExtractPantoneCore(p.Name).ToUpperInvariant() == core)
                            ?? items.FirstOrDefault(p => ExtractPantoneCore(p.Name).ToUpperInvariant().StartsWith(core));

                if (match != null)
                {
                    PantoneListBox.SelectedItem = match;
                    PantoneListBox.ScrollIntoView(match);
                }
                else
                {
                    PantoneListBox.SelectedItem = null;
                }
            }
        }

        private void PantoneListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (PantoneListBox.SelectedItem is PantoneItem sel)
            {
                // 顯示 core（不包含 PANTONE 與 C）
                DlgPantone.Text = ExtractPantoneCore(sel.Name);
                var c = sel.Color;
                SetColorFields(c);
                UpdatePreview(c);
                PantonePreviewBorder.Background = new SolidColorBrush(c);

                // 標記為來自 Pantone 清單選取
                _isPantoneSelected = true;
            }
            else
            {
                // 若取消選取，視為非 Pantone 操作（不自動保留）
                _isPantoneSelected = false;
            }
        }

        private void GeneratePalette()
        {
            _palW = 360; // 寬使用 360 讓 hue 對應更直覺
            _palH = 256;

            var stride = _palW * 4;
            _palettePixels = new byte[_palH * stride];

            for (int y = 0; y < _palH; y++)
            {
                // y -> value (從上到下由高到低)
                double v = 1.0 - (double)y / (_palH - 1);

                for (int x = 0; x < _palW; x++)
                {
                    // x -> hue 0..360
                    double h = (double)x / (_palW - 1) * 360.0;
                    double s = 1.0; // 保持飽和度最大，讓調色盤直覺
                    var (r, g, b) = HsvToRgb(h, s, v);

                    int idx = (y * stride) + (x * 4);
                    _palettePixels[idx + 0] = b;
                    _palettePixels[idx + 1] = g;
                    _palettePixels[idx + 2] = r;
                    _palettePixels[idx + 3] = 255;
                }
            }

            var bitmap = BitmapSource.Create(_palW, _palH, 96, 96, PixelFormats.Bgra32, null, _palettePixels, stride);
            PaletteImage.Source = bitmap;
        }

        private static (byte r, byte g, byte b) HsvToRgb(double h, double s, double v)
        {
            // h: 0-360, s,v: 0-1
            if (s <= 0.0)
            {
                byte val = (byte)Math.Round(255 * v);
                return (val, val, val);
            }

            double hh = h;
            if (hh >= 360.0) hh = 0.0;
            hh /= 60.0;
            int i = (int)Math.Floor(hh);
            double ff = hh - i;
            double p = v * (1.0 - s);
            double q = v * (1.0 - (s * ff));
            double t = v * (1.0 - (s * (1.0 - ff)));

            double r, g, b;
            switch (i)
            {
                case 0:
                    r = v; g = t; b = p; break;
                case 1:
                    r = q; g = v; b = p; break;
                case 2:
                    r = p; g = v; b = t; break;
                case 3:
                    r = p; g = q; b = v; break;
                case 4:
                    r = t; g = p; b = v; break;
                case 5:
                default:
                    r = v; g = p; b = q; break;
            }
            return ((byte)Math.Round(255 * r), (byte)Math.Round(255 * g), (byte)Math.Round(255 * b));
        }

        private void PaletteImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try { PaletteImage.CaptureMouse(); } catch { }
            _isPaletteDragging = true;

            PickColorFromPalette(e);
            e.Handled = true;
        }

        private void PaletteImage_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isPaletteDragging || e.LeftButton == MouseButtonState.Pressed)
            {
                PickColorFromPalette(e);
            }
        }

        private void PaletteImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            PickColorFromPalette(e);

            _isPaletteDragging = false;
            try { PaletteImage.ReleaseMouseCapture(); } catch { }

            e.Handled = true;
        }

        private void PaletteImage_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_isPaletteDragging)
            {
                _isPaletteDragging = false;
                try { PaletteImage.ReleaseMouseCapture(); } catch { }
            }

            Mouse.OverrideCursor = null;
        }

        private void PickColorFromPalette(MouseEventArgs e)
        {
            if (PaletteImage.Source == null || _palettePixels.Length == 0) return;

            var pos = e.GetPosition(PaletteImage);
            double imgW = PaletteImage.ActualWidth;
            double imgH = PaletteImage.ActualHeight;
            if (imgW <= 0 || imgH <= 0) return;

            int ix = (int)Math.Floor(pos.X * _palW / imgW);
            int iy = (int)Math.Floor(pos.Y * _palH / imgH);
            ix = Math.Max(0, Math.Min(_palW - 1, ix));
            iy = Math.Max(0, Math.Min(_palH - 1, iy));

            int stride = _palW * 4;
            int idx = iy * stride + ix * 4;
            if (idx < 0 || idx + 3 >= _palettePixels.Length) return;

            byte b = _palettePixels[idx + 0];
            byte g = _palettePixels[idx + 1];
            byte r = _palettePixels[idx + 2];

            var col = Color.FromRgb(r, g, b);
            SetColorFields(col);
            UpdatePreview(col);

            // 從調色盤選色 -> 非 Pantone 清單選取
            _isPantoneSelected = false;
        }

        private void SetColorFields(Color c)
        {
            DlgR.Text = c.R.ToString();
            DlgG.Text = c.G.ToString();
            DlgB.Text = c.B.ToString();

            var (cC, cM, cY, cK) = RgbToCmyk(c);
            DlgC.Text = Math.Round(cC * 100).ToString(CultureInfo.InvariantCulture);
            DlgM.Text = Math.Round(cM * 100).ToString(CultureInfo.InvariantCulture);
            DlgY.Text = Math.Round(cY * 100).ToString(CultureInfo.InvariantCulture);
            DlgK.Text = Math.Round(cK * 100).ToString(CultureInfo.InvariantCulture);
        }

        private void UpdatePreview(Color c)
        {
            PreviewBorder.Background = new SolidColorBrush(c);
            PreviewHexText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            SelectedColor = c;

            try
            {
                PantonePreviewBorder.Background = new SolidColorBrush(c);
            }
            catch { }
        }

        private void DlgRgb_LostFocus(object? sender, RoutedEventArgs e)
        {
            if (byte.TryParse(DlgR.Text, out var r) &&
                byte.TryParse(DlgG.Text, out var g) &&
                byte.TryParse(DlgB.Text, out var b))
            {
                var c = Color.FromRgb(r, g, b);
                SetColorFields(c);
                UpdatePreview(c);

                // 手動修改 RGB -> 視為非 Pantone
                _isPantoneSelected = false;
            }
        }

        private void DlgCmyk_LostFocus(object? sender, RoutedEventArgs e)
        {
            bool okC = double.TryParse(DlgC.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var c);
            bool okM = double.TryParse(DlgM.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var m);
            bool okY = double.TryParse(DlgY.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var y);
            bool okK = double.TryParse(DlgK.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var k);

            if (okC && okM && okY && okK)
            {
                c = Clamp01(c / 100.0);
                m = Clamp01(m / 100.0);
                y = Clamp01(y / 100.0);
                k = Clamp01(k / 100.0);

                var r = (byte)Math.Round(255 * (1 - c) * (1 - k));
                var g = (byte)Math.Round(255 * (1 - m) * (1 - k));
                var b = (byte)Math.Round(255 * (1 - y) * (1 - k));

                var col = Color.FromRgb(r, g, b);
                SetColorFields(col);
                UpdatePreview(col);

                // 手動修改 CMYK -> 視為非 Pantone
                _isPantoneSelected = false;
            }
        }

        private void DlgPantone_LostFocus(object? sender, RoutedEventArgs e)
        {
            var core = DlgPantone.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(core)) 
            {
                _isPantoneSelected = false;
                return;
            }

            var full = BuildFullPantone(core);

            if (!string.IsNullOrEmpty(full) && TryGetPantoneColor(full, out var col))
            {
                DlgPantone.Text = ExtractPantoneCore(full);
                SetColorFields(col);
                UpdatePreview(col);

                // 成功對應 Pantone -> 標記為 Pantone 選取
                _isPantoneSelected = true;
            }
            else
            {
                // 仍嘗試高亮（即使無完全對應也會嘗試局部比對）
                HighlightPantoneByCore(core);

                // 若無完全對應，當前不視為有效 Pantone 選取
                _isPantoneSelected = false;
            }
        }

        private static bool TryGetPantoneColor(string pantoneText, out Color color)
        {
            if (PantoneMap.TryGetValue(pantoneText, out var c))
            {
                color = c;
                return true;
            }
            color = Colors.Transparent;
            return false;
        }

        private static (double c, double m, double y, double k) RgbToCmyk(Color color)
        {
            double r = color.R / 255.0;
            double g = color.G / 255.0;
            double b = color.B / 255.0;

            double k = 1 - Math.Max(r, Math.Max(g, b));
            if (k >= 1.0 - 1e-6)
                return (0, 0, 0, 1);

            double c = (1 - r - k) / (1 - k);
            double m = (1 - g - k) / (1 - k);
            double y = (1 - b - k) / (1 - k);
            return (c, m, y, k);
        }

        private static double Clamp01(double v) => Math.Max(0, Math.Min(1, v));

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            // 只有在確定為 Pantone 選取（來自清單或有效輸入）時回傳完整 PANTONE 字串
            if (_isPantoneSelected)
            {
                SelectedPantone = BuildFullPantone(DlgPantone.Text?.Trim() ?? string.Empty);
            }
            else
            {
                SelectedPantone = string.Empty;
            }

            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        // ===== 新增：PantoneItem 類型，供 ListBox 綁定色號與色彩 =====
        private sealed class PantoneItem
        {
            public string Name { get; }
            public Color Color { get; }
            public PantoneItem(string name, Color color)
            {
                Name = name;
                Color = color;
            }
        }

        // ===== 新增：Helper 以抽出 core（PANTONE 與 C 之間）並組合完整字串 =====
        private static string ExtractPantoneCore(string fullOrCore)
        {
            if (string.IsNullOrWhiteSpace(fullOrCore)) return string.Empty;

            var s = fullOrCore.Trim();
            var m = Regex.Match(s, @"PANTONE\s*(.+?)\s*C\b", RegexOptions.IgnoreCase);
            if (m.Success && m.Groups.Count > 1)
            {
                return m.Groups[1].Value.Trim();
            }

            s = Regex.Replace(s, @"\bPANTONE\b", "", RegexOptions.IgnoreCase).Trim();
            s = Regex.Replace(s, @"\bC\b$", "", RegexOptions.IgnoreCase).Trim();
            return s;
        }

        private static string BuildFullPantone(string coreOrFull)
        {
            if (string.IsNullOrWhiteSpace(coreOrFull)) return string.Empty;

            var s = coreOrFull.Trim();

            if (Regex.IsMatch(s, @"\bPANTONE\b", RegexOptions.IgnoreCase) && Regex.IsMatch(s, @"\bC\b", RegexOptions.IgnoreCase))
            {
                var core = ExtractPantoneCore(s);
                return $"PANTONE {core} C".ToUpperInvariant();
            }

            var coreOnly = ExtractPantoneCore(s);
            return $"PANTONE {coreOnly} C".ToUpperInvariant();
        }
    }
}