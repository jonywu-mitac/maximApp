using System;
using System.Windows.Media;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Linq;

namespace maximApp
{
    public partial class MainWindow : Window
    {
        private bool _textToolActive = false;
        private TextBox? _selectedTextBox;

        // baseline 顯示用
        private Line? _baselineLine;

        // 拖曳相關狀態
        private bool _isDragging = false;
        private Point _dragStart;
        private TextBox? _draggedTextBox;
        private double _origLeft, _origTop;

        // 單擊 vs 拖曳 區分用
        private bool _mouseDownOverTextBox = false;
        private TextBox? _mouseDownTextBox = null;
        private const double DragThreshold = 4.0; // pixel
        private const double _baselineHorizontalPadding = 0; // baseline 左右延伸的像素緩衝

        // --- 新增：字型預覽相關狀態 ---
        private FontFamily? _fontPreviewOriginalFamily = null;
        private bool _isFontPreviewing = false;
        private ComboBoxItem? _lastHoveredFontItem = null;

        // 將常用的字型大小選項改為 static readonly 欄位
        private static readonly string[] _fontSizeOptions = { "5", "6", "7", "8", "9", "10", "11", "12", "13", "14", "15", "16", "18", "20", "24", "30" };

        // --- 新增：記錄 color input 編輯前字串（用於 Esc 還原） ---
        private string? _colorInputOriginalText = null;

        // --- 新增：頁面矩形儲存 ---
        private Rectangle? _pageRectangle = null;

        public MainWindow()
        {
            InitializeComponent();
            // 新增這一行，將 XAML 中的 ComboBox 指派給欄位
            FontSizeComboBox = (ComboBox)this.FindName("FontSizeComboBox");

            PopulateFonts();
            PopulateFontSizes();

            // 讓 Canvas 可接收 Focus
            EditCanvas.Focusable = true;
            EditCanvas.Cursor = Cursors.Arrow;

            // 預設啟用選取/移動工具
            SelectMoveToggle.Checked += SelectMoveToggle_Checked;
            SelectMoveToggle.Unchecked += SelectMoveToggle_Unchecked;
            TextToolToggle.Checked += TextToolToggle_Checked;
            TextToolToggle.Unchecked += TextToolToggle_Unchecked;

            SelectMoveToggle.IsChecked = true;

            // 快捷鍵：F2 直接編輯右側文字內容欄位
            // 改為訂閱 PreviewKeyDown，以便在 TextBox 等 control 之前接收到 Delete/Backspace
            this.PreviewKeyDown += MainWindow_KeyDown;

            // 新增：在下拉開啟/關閉時處理滑鼠移動以實作字型預覽
            FontComboBox.DropDownOpened += FontComboBox_DropDownOpened;
            FontComboBox.DropDownClosed += FontComboBox_DropDownClosed;

            // 字型大小欄位事件（下拉或直接輸入）
            FontSizeComboBox.SelectionChanged += FontSizeComboBox_SelectionChanged;
            FontSizeComboBox.LostFocus += FontSizeComboBox_LostFocus;
            FontSizeComboBox.PreviewKeyDown += FontSizeComboBox_PreviewKeyDown;

            // 新增：ColorInput 事件綁定（允許直接輸入 HEX）
            ColorInputTextBox.PreviewKeyDown += ColorInputTextBox_PreviewKeyDown;
            ColorInputTextBox.LostFocus += ColorInputTextBox_LostFocus;
            ColorInputTextBox.GotKeyboardFocus += (s, e) => { _colorInputOriginalText = ColorInputTextBox.Text; };

            // 新增：ColorInput 準備
            // (事件改綁至 ColorPreviewBorder 在 XAML 中註冊，故此處不再註冊 ColorInputTextBox 的事件)
        }

        private void MainWindow_KeyDown(object? sender, KeyEventArgs e)
        {
            // Delete / Backspace：在 select/move 模式且目前有選取物件時刪除該物件
            // 若目前焦點在任何 TextBox（代表使用者正在編輯右側屬性或在畫布內編輯文字），則不要刪除
            if ((e.Key == Key.Delete || e.Key == Key.Back) &&
                _selectedTextBox != null &&
                SelectMoveToggle.IsChecked == true)
            {
                if (!(Keyboard.FocusedElement is TextBox))
                {
                    // 若正在拖曳，先結束拖曚
                    if (_isDragging)
                    {
                        EndDrag();
                    }

                    // 釋放選取物件可能的 mouse capture
                    try { _selectedTextBox.ReleaseMouseCapture(); } catch { }

                    // 從 Canvas 中移除該 TextBox，並清除選取狀態與屬性面板
                    EditCanvas.Children.Remove(_selectedTextBox);
                    DeselectSelectedTextBox();

                    e.Handled = true;
                    return;
                }
            }

            // F2 保持原先行為：將右側 ContentTextBox focus 並全選
            if (e.Key == Key.F2 && _selectedTextBox != null)
            {
                ContentTextBox.Focus();
                ContentTextBox.SelectAll();
                e.Handled = true;
            }
        }

        private void SelectMoveToggle_Checked(object? sender, RoutedEventArgs e)
        {
            _textToolActive = false;
            EditCanvas.Cursor = Cursors.Arrow;

            // 互斥：取消文字工具
            if (TextToolToggle.IsChecked == true)
                TextToolToggle.IsChecked = false;
        }

        private void SelectMoveToggle_Unchecked(object? sender, RoutedEventArgs e)
        {
            // 若被取消但文字工具也沒啟用 -> 保持游標為 Arrow
            if (TextToolToggle.IsChecked != true)
                EditCanvas.Cursor = Cursors.Arrow;
        }

        private void TextToolToggle_Checked(object? sender, RoutedEventArgs e)
        {
            _textToolActive = true;
            EditCanvas.Cursor = Cursors.Cross;

            // 互斥：取消選取/移動工具
            if (SelectMoveToggle.IsChecked == true)
                SelectMoveToggle.IsChecked = false;
        }

        private void TextToolToggle_Unchecked(object? sender, RoutedEventArgs e)
        {
            _textToolActive = false;
            EditCanvas.Cursor = Cursors.Arrow;

            // 可自動回到 SelectMove 模式（選用）
            SelectMoveToggle.IsChecked = true;
        }

        private void PopulateFonts()
        {
            foreach (var f in Fonts.SystemFontFamilies.OrderBy(ff => ff.Source))
            {
                FontComboBox.Items.Add(f.Source);
            }
        }

        // 新增：建立 5pt 到 30pt 的選項（文字輸入仍然可用）
        private void PopulateFontSizes()
        {
            foreach (var size in _fontSizeOptions)
            {
                FontSizeComboBox.Items.Add(size);
            }
        }

        private void EditCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;

            if (FindAncestor<TextBox>(source) is TextBox hitTextBox)
            {
                // 點在既有文字物件上
                // 若為選取/移動工具 -> 選取但不要進入可編輯狀態（除非使用者雙擊或按 F2）
                if (SelectMoveToggle.IsChecked == true)
                {
                    SelectTextBox(hitTextBox);
                    e.Handled = true;
                    return;
                }

                // 若為文字工具 -> 讓 TextBox 處理（進入編輯）
                return;
            }

            // 點在空白處：
            if (_selectedTextBox != null)
            {
                // 有選取 -> 取消選取並還原為 select/move（使用者要求）
                DeselectSelectedTextBox();
                e.Handled = true;
                return;
            }

            // 沒有選取且文字工具啟用 -> 新增文字
            if (_textToolActive)
            {
                var pos = e.GetPosition(EditCanvas);

                var tb = CreateEditableTextBox();

                Canvas.SetLeft(tb, pos.X);
                Canvas.SetTop(tb, pos.Y);
                EditCanvas.Children.Add(tb);

                AttachTextBoxHandlers(tb);

                // 調整大小以緊貼文字內容（包含 Padding/Border），並附加 10px 緩衝
                AdjustTextBoxToFit(tb);

                // 選取新建立的物件，但不直接進入輸入編輯（文字工具僅負責建立）
                SelectTextBox(tb);

                // 建立完成後自動切回選取/移動工具
                TextToolToggle.IsChecked = false; // 會觸發 TextToolToggle_Unchecked 並把 SelectMoveToggle 設為 true

                e.Handled = true;
            }
        }

        private static TextBox CreateEditableTextBox()
        {
            return new TextBox
            {
                Text = "NEW TEXT",
                FontSize = PtToWpf(12),
                FontFamily = new FontFamily("Segoe UI"),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent, // 預設隱藏（透明），但保留 Thickness = 1
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                AcceptsReturn = false,
                MinWidth = 40,
                IsReadOnly = false, // 保持可編輯，但不會自動 focus
                FocusVisualStyle = null // 取消系統 focus visual 避免 hover/focus 顯示預設外框
            };
        }

        private void AttachTextBoxHandlers(TextBox tb)
        {
            tb.GotKeyboardFocus += (s, ev) => SelectTextBox(tb);

            tb.PreviewMouseLeftButtonDown += (s, ev) =>
            {
                // 若為選取/移動工具：
                if (SelectMoveToggle.IsChecked == true)
                {
                    // 單次點擊：立即選取並啟用屬性面板，但不要立刻開始拖曳。
                    SelectTextBox(tb);

                    // 記錄 mouse-down 狀態，供 MouseMove 判斷是否要開始拖曳
                    _mouseDownOverTextBox = true;
                    _mouseDownTextBox = tb;
                    _dragStart = ev.GetPosition(EditCanvas);
                    _origLeft = Canvas.GetLeft(tb);
                    _origTop = Canvas.GetTop(tb);

                    // capture mouse 以便在 Move 時能持續追蹤
                    tb.CaptureMouse();

                    // 標記為已處理，避免 TextBox 自行進入編輯模式（除非雙擊或按 F2）
                    ev.Handled = true;
                    return;
                }

                // 若為文字工具 -> 繼續處理為新增文字物件
                return;
            };

            // 新增：避免 hover 時顯示外框（只有點擊/選取才顯示）
            tb.MouseEnter += (s, ev) =>
            {
                // 若不是目前選取或正在拖曪的 textbox，強制使用透明 borderBrush（覆蓋可能的 template triggers）
                if (!ReferenceEquals(_selectedTextBox, tb) && !ReferenceEquals(_draggedTextBox, tb))
                {
                    tb.BorderBrush = Brushes.Transparent;
                }
            };
            tb.MouseLeave += (s, ev) =>
            {
                if (!ReferenceEquals(_selectedTextBox, tb) && !ReferenceEquals(_draggedTextBox, tb))
                {
                    tb.BorderBrush = Brushes.Transparent;
                }
            };

            // 修改：只在焦點不在右側屬性面板時才取消選取（避免開啟 FontComboBox 就被取消選取）
            tb.LostKeyboardFocus += (s, ev) =>
            {
                var focused = Keyboard.FocusedElement as DependencyObject;
                if (!IsFocusOnPropertyPanel(focused))
                {
                    DeselectSelectedTextBox();
                }
            };

            tb.MouseDoubleClick += (s, ev) =>
            {
                // 若某些情況下沒被 PreviewMouseLeftButtonDown 處理到雙擊，可以在這裡補強
                if (SelectMoveToggle.IsChecked == true)
                {
                    SelectTextBox(tb);
                    tb.Focus();
                    tb.SelectAll();
                    ev.Handled = true;
                }
            };

            tb.PreviewMouseLeftButtonUp += (s, ev) =>
            {
                // 如果是拖曳中，在 MouseLeftButtonUp 時結束拖曱
                if (_isDragging && _draggedTextBox == tb)
                {
                    EndDrag();
                    ev.Handled = true;
                    return;
                }

                // 如果按下但未超過拖曷閾值 -> 視為單擊（已於 PreviewMouseLeftButtonDown 選取）
                if (_mouseDownOverTextBox && _mouseDownTextBox == tb)
                {
                    // 釋放 capture 並清除旗標，保留選取狀態以便屬性面板編輯
                    try { tb.ReleaseMouseCapture(); } catch { }
                    _mouseDownOverTextBox = false;
                    _mouseDownTextBox = null;

                    // 標記已處理，避免 TextBox 進入編輯狀態（除非使用者雙擊或按 F2）
                    ev.Handled = true;
                }
            };

            // 當文字或字型等變更時自動調整大小以貼合內容
            tb.TextChanged += (s, ev) => AdjustTextBoxToFit(tb);
            tb.SizeChanged += (s, ev) =>
            {
                // 如果有外部樣式或模板導致尺寸變化，確保不小於緊貼內容的尺寸
                var measured = MeasureTextBoxTightSize(tb);
                if (tb.Width < measured.Width) tb.Width = measured.Width;
                if (tb.Height < measured.Height) tb.Height = measured.Height;
            };
        }

        private void StartDrag(TextBox tb, MouseButtonEventArgs ev)
        {
            _isDragging = true;
            _draggedTextBox = tb;
            _dragStart = ev.GetPosition(EditCanvas);
            _origLeft = Canvas.GetLeft(tb);
            _origTop = Canvas.GetTop(tb);
            tb.CaptureMouse();

            // 確保拖曳時顯示選取外觀
            ShowSelectionVisual(tb);
        }

        private void EditCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            // 若剛按下但尚未決定是否為拖曳，判斷是否超過閾值以啟動拖曳
            if (!_isDragging && _mouseDownOverTextBox && _mouseDownTextBox != null && Mouse.LeftButton == MouseButtonState.Pressed)
            {
                var pos = e.GetPosition(EditCanvas);
                var dx = pos.X - _dragStart.X;
                var dy = pos.Y - _dragStart.Y;
                var distSq = dx * dx + dy * dy;
                if (distSq >= DragThreshold * DragThreshold)
                {
                    // 啟動拖曳（使用先前記錄的 _origLeft/_origTop/_dragStart）
                    _isDragging = true;
                    _draggedTextBox = _mouseDownTextBox;

                    // 顯示拖曱時的選取外觀（如果還沒顯示)
                    if (_draggedTextBox != null)
                        ShowSelectionVisual(_draggedTextBox);

                    // 不清除 mouseDown flag 直到結束拖曱或 mouseup
                }
            }

            if (_isDragging && _draggedTextBox is not null)
            {
                var pos = e.GetPosition(EditCanvas);
                var dx = pos.X - _dragStart.X;
                var dy = pos.Y - _dragStart.Y;
                Canvas.SetLeft(_draggedTextBox, _origLeft + dx);
                Canvas.SetTop(_draggedTextBox, _origTop + dy);

                // 更新 baseline 位置
                UpdateBaselineFor(_draggedTextBox);
            }
        }

        private void EditCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isDragging)
            {
                EndDrag();
                e.Handled = true;
                return;
            }

            // 若有 mouse-down 狀態但未拖曳，清除狀態
            if (_mouseDownOverTextBox && _mouseDownTextBox != null)
            {
                try { _mouseDownTextBox.ReleaseMouseCapture(); } catch { }
                _mouseDownOverTextBox = false;
                _mouseDownTextBox = null;
                e.Handled = true;
            }
        }

        private void EndDrag()
        {
            if (_draggedTextBox != null)
            {
                try { _draggedTextBox.ReleaseMouseCapture(); } catch { }
            }
            _isDragging = false;
            _draggedTextBox = null;

            // 清除任何尚未重置的 mouse-down 狀態
            _mouseDownOverTextBox = false;
            _mouseDownTextBox = null;
        }

        private void SelectTextBox(TextBox tb)
        {
            // 隱藏先前選取項的視覺（若不同）
            if (_selectedTextBox != null && !ReferenceEquals(_selectedTextBox, tb))
            {
                HideSelectionVisual(_selectedTextBox);
            }

            _selectedTextBox = tb;
            // 顯示選取外觀
            ShowSelectionVisual(tb);

            UpdatePropertyPanelFromSelected();
            EnablePropertyControls(true);

            // 顯示 baseline
            ShowBaselineFor(tb);
        }

        private void DeselectSelectedTextBox()
        {
            if (_selectedTextBox != null)
            {
                // 隱藏選取外觀
                HideSelectionVisual(_selectedTextBox);

                EditCanvas.Focus();
                _selectedTextBox = null;
            }

            // 移除 baseline
            RemoveBaseline();

            EnablePropertyControls(false);

            // 還原游標與文字工具（回到 select/move） 
            TextToolToggle.IsChecked = false; // 會觸發 TextToolToggle_Unchecked，並把 SelectMoveToggle 設為 true
            SelectMoveToggle.IsChecked = true;
            EditCanvas.Cursor = Cursors.Arrow;
        }

        private void UpdatePropertyPanelFromSelected()
        {
            if (_selectedTextBox == null) return;

            ContentTextBox.Text = _selectedTextBox.Text;
            FontComboBox.SelectedItem = _selectedTextBox.FontFamily.Source;

            var ptStr = WpfToPt(_selectedTextBox.FontSize).ToString("F0", CultureInfo.InvariantCulture);
            FontSizeComboBox.Text = ptStr;
            if (FontSizeComboBox.Items.Contains(ptStr))
                FontSizeComboBox.SelectedItem = ptStr;
            else
                FontSizeComboBox.SelectedItem = null;

            if (_selectedTextBox.Foreground is SolidColorBrush scb)
            {
                RTextBox.Text = scb.Color.R.ToString();
                GTextBox.Text = scb.Color.G.ToString();
                BTextBox.Text = scb.Color.B.ToString();

                // 更新新的輸入格 / 預覽（使用 Tag 作為可能的 Pantone 字串）
                UpdateColorPreview(scb.Color, (_selectedTextBox.Tag as string) ?? string.Empty);
            }
            else
            {
                RTextBox.Text = GTextBox.Text = BTextBox.Text = "";
                UpdateColorPreview(Colors.Transparent, string.Empty);
            }
        }

        // RGB -> CMYK（0..1）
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

        // 當使用者點擊顏色輸入格時，開啟自訂 Color Picker 視窗
        private void ColorInputTextBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_selectedTextBox == null) return;

            // 初始顏色與 pantone（若有）
            Color initialColor = Colors.Black;
            string initialPantone = string.Empty;
            if (_selectedTextBox.Foreground is SolidColorBrush scb)
            {
                initialColor = scb.Color;
            }
            if (_selectedTextBox.Tag is string t)
                initialPantone = t;

            var dlg = new ColorPickerWindow(initialColor, initialPantone) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                // 使用者按下 OK，套用顏色與 Pantone
                var chosenColor = dlg.SelectedColor;
                var chosenPantone = dlg.SelectedPantone;

                _selectedTextBox.Foreground = new SolidColorBrush(chosenColor);

                // 更新隱藏的 RGB 欄位
                RTextBox.Text = chosenColor.R.ToString();
                GTextBox.Text = chosenColor.G.ToString();
                BTextBox.Text = chosenColor.B.ToString();

                // 若 ColorPicker 回傳 Pantone（或空字串），將它儲存在 Tag
                _selectedTextBox.Tag = chosenPantone;

                // 更新 ColorInput 顯示與預覽（PantoneDisplay 由 UpdateColorPreview 處理）
                UpdateColorPreview(chosenColor, chosenPantone);
            }

            e.Handled = true;
        }

        // 用於更新右側屬性面板中的色塊預覽 / 輸入格文字 / Pantone 顯示
        private void UpdateColorPreview(Color color, string pantone)
        {
            ColorPreviewBorder.Background = new SolidColorBrush(color);
            ColorInputTextBox.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            PantoneDisplayTextBlock.Text = string.IsNullOrWhiteSpace(pantone) ? "—" : pantone;
        }

        // 新增：處理 ColorInput 的鍵盤與失焦行為
        private void ColorInputTextBox_PreviewKeyDown(object? sender, KeyEventArgs e)
        {
            if (_selectedTextBox == null) return;

            if (e.Key == Key.Enter)
            {
                ApplyHexColorFromInput();
                EditCanvas.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                RevertColorInputToSelected();
                EditCanvas.Focus();
                e.Handled = true;
            }
        }

        private void ColorInputTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            // 失去焦點自動套用輸入（若為有效 HEX）
            ApplyHexColorFromInput();
        }

        private void RevertColorInputToSelected()
        {
            if (_selectedTextBox == null) return;
            if (_selectedTextBox.Foreground is SolidColorBrush scb)
            {
                ColorInputTextBox.Text = $"#{scb.Color.R:X2}{scb.Color.G:X2}{scb.Color.B:X2}";
            }
            else if (!string.IsNullOrEmpty(_colorInputOriginalText))
            {
                ColorInputTextBox.Text = _colorInputOriginalText;
            }
        }

        private void ApplyHexColorFromInput()
        {
            if (_selectedTextBox == null) return;

            var raw = (ColorInputTextBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(raw))
            {
                RevertColorInputToSelected();
                return;
            }

            if (raw.StartsWith("#")) raw = raw.Substring(1);

            // 支援 3 字元縮寫（e.g. F0A -> FF00AA）
            if (raw.Length == 3)
            {
                raw = string.Concat(raw.Select(c => $"{c}{c}"));
            }

            if (raw.Length != 6)
            {
                // 無效 -> 還原
                RevertColorInputToSelected();
                return;
            }

            try
            {
                byte r = byte.Parse(raw.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                byte g = byte.Parse(raw.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                byte b = byte.Parse(raw.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

                var color = Color.FromRgb(r, g, b);

                _selectedTextBox.Foreground = new SolidColorBrush(color);

                // 更新隱藏的 RGB 欄位
                RTextBox.Text = r.ToString();
                GTextBox.Text = g.ToString();
                BTextBox.Text = b.ToString();

                // 嘗試由 Color 找對應的 PANTONE（嚴格比對 RGB）
                string matchedPantone = string.Empty;
                if (ColorPickerWindow.TryFindPantoneByColor(color, out var found))
                {
                    matchedPantone = found;
                    _selectedTextBox.Tag = matchedPantone;
                }
                else
                {
                    // 無對應 PANTONE -> 清除 Tag
                    _selectedTextBox.Tag = string.Empty;
                }

                // 更新預覽（Pantone 會依 matchedPantone 顯示或顯示「—」）
                UpdateColorPreview(color, matchedPantone);

                // 更新原始文字以便 Esc 還原基準
                _colorInputOriginalText = ColorInputTextBox.Text;
            }
            catch
            {
                // 解析失敗 -> 還原
                RevertColorInputToSelected();
            }
        }

        // 顯示選取/拖曳時的外觀（統一管理）
        private static void ShowSelectionVisual(TextBox tb)
        {
            if (tb == null) return;
            tb.BorderBrush = Brushes.DodgerBlue;
            tb.BorderThickness = new Thickness(1);
        }

        // 隱藏選取外觀（未選取時）—保留 Thickness=1，但用透明 brush 隱藏視覺
        private static void HideSelectionVisual(TextBox tb)
        {
            if (tb == null) return;
            tb.BorderBrush = Brushes.Transparent;
            tb.BorderThickness = new Thickness(1);
        }

        // UI events
        private void ContentTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // 只有在使用者實際在右側欄位輸入（有焦點）時，才把文字回寫到畫布上的 TextBox
            if (_selectedTextBox != null && ContentTextBox.IsFocused)
            {
                _selectedTextBox.Text = ContentTextBox.Text;
                // TextChanged handler on the TextBox will auto-adjust size
            }
        }

        private void FontComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_selectedTextBox != null && FontComboBox.SelectedItem is string fname)
            {
                _selectedTextBox.FontFamily = new FontFamily(fname);
                AdjustTextBoxToFit(_selectedTextBox);

                // 選擇後確定狀態，清除任何預覽暫存
                _isFontPreviewing = false;
                _fontPreviewOriginalFamily = null;
                _lastHoveredFontItem = null;
            }
        }

        // 新：當使用者在 ComboBox 選擇數值
        private void FontSizeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_selectedTextBox == null) return;
            if (FontSizeComboBox.SelectedItem is string s &&
                double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var pt))
            {
                _selectedTextBox.FontSize = PtToWpf(pt);
                AdjustTextBoxToFit(_selectedTextBox);
            }
        }

        // 新：統一應用輸入或選擇的字型大小文字（text）
        private void ApplyFontSizeFromText(string text)
        {
            if (_selectedTextBox == null) return;
            if (double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var pt))
            {
                _selectedTextBox.FontSize = PtToWpf(pt);
                AdjustTextBoxToFit(_selectedTextBox);
            }
            else
            {
                // 還原為實際字型大小
                FontSizeComboBox.Text = WpfToPt(_selectedTextBox.FontSize).ToString("F0", CultureInfo.InvariantCulture);
            }
        }

        // 新：當使用者在 ComboBox 編輯完成（失去焦點）時套用
        private void FontSizeComboBox_LostFocus(object sender, RoutedEventArgs e)
        {
            ApplyFontSizeFromText(FontSizeComboBox.Text);
        }

        // 新：支援按 Enter 套用並把焦點還給 Canvas（避免系統發出聲音）
        private void FontSizeComboBox_PreviewKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyFontSizeFromText(FontSizeComboBox.Text);
                EditCanvas.Focus();
                e.Handled = true;
            }
        }

        private void RgbTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_selectedTextBox == null) return;
            if (byte.TryParse(RTextBox.Text, out var r) &&
                byte.TryParse(GTextBox.Text, out var g) &&
                byte.TryParse(BTextBox.Text, out var b))
            {
                _selectedTextBox.Foreground = new SolidColorBrush(Color.FromRgb(r, g, b));
            }
        }

        private void CmykTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            // 此方法已移除 UI，保留空實作以避免二次改動造成編譯問題（可刪除）
        }

        // --- 改用：FontComboBox 下拉時監聽 PreviewMouseMove 以實作預覽 ---
        private void FontComboBox_DropDownOpened(object? sender, EventArgs e)
        {
            FontComboBox.PreviewMouseMove += FontComboBox_PreviewMouseMove;
            FontComboBox.PreviewMouseLeftButtonDown += FontComboBox_PreviewMouseLeftButtonDown;
            // 新增：監聽鍵盤事件以支援上下鍵預覽
            FontComboBox.PreviewKeyDown += FontComboBox_PreviewKeyDown;
            _lastHoveredFontItem = null;
        }

        private void FontComboBox_DropDownClosed(object? sender, EventArgs e)
        {
            FontComboBox.PreviewMouseMove -= FontComboBox_PreviewMouseMove;
            FontComboBox.PreviewMouseLeftButtonDown -= FontComboBox_PreviewMouseLeftButtonDown;
            FontComboBox.PreviewKeyDown -= FontComboBox_PreviewKeyDown;
            _lastHoveredFontItem = null;
            RestoreFontAfterPreview();
        }

        private void FontComboBox_PreviewMouseMove(object? sender, MouseEventArgs e)
        {
            if (_selectedTextBox == null) return;

            var src = e.OriginalSource as DependencyObject;
            if (ItemsControl.ContainerFromElement(FontComboBox, src) is ComboBoxItem item)
            {
                // 移到新的項目
                if (!ReferenceEquals(item, _lastHoveredFontItem))
                {
                    _lastHoveredFontItem = item;

                    if (!_isFontPreviewing)
                    {
                        _fontPreviewOriginalFamily = _selectedTextBox.FontFamily;
                        _isFontPreviewing = true;
                    }

                    if (item.Content is string fname)
                    {
                        try
                        {
                            _selectedTextBox.FontFamily = new FontFamily(fname);
                            AdjustTextBoxToFit(_selectedTextBox);
                            UpdateBaselineFor(_selectedTextBox);
                        }
                        catch
                        {
                            // 忽略無效字型
                        }
                    }
                }
            }
            else
            {
                // 游標不在任何項目上 -> 還原（符合「離開時還原」需求）
                if (_isFontPreviewing)
                {
                    if (_fontPreviewOriginalFamily != null)
                        _selectedTextBox.FontFamily = _fontPreviewOriginalFamily;

                    AdjustTextBoxToFit(_selectedTextBox);
                    UpdateBaselineFor(_selectedTextBox);

                    _fontPreviewOriginalFamily = null;
                    _lastHoveredFontItem = null;
                }
            }
        }

        private void FontComboBox_PreviewMouseLeftButtonDown(object? sender, MouseButtonEventArgs e)
        {
            // 點選某項時，把該字型套用為正式選擇（SelectionChanged 也會處理）
            if (_selectedTextBox == null) return;

            var src = e.OriginalSource as DependencyObject;
            if (ItemsControl.ContainerFromElement(FontComboBox, src) is ComboBoxItem item)
            {
                if (item.Content is string fname)
                {
                    try
                    {
                        _selectedTextBox.FontFamily = new FontFamily(fname);
                        AdjustTextBoxToFit(_selectedTextBox);
                        UpdateBaselineFor(_selectedTextBox);
                    }
                    catch { }
                }
            }

            // 清除預覽暫存，讓 SelectionChanged 決定最終狀態
            _isFontPreviewing = false;
            _fontPreviewOriginalFamily = null;
            _lastHoveredFontItem = null;
        }

        // 新增：處理上下鍵等鍵盤導航，使用 Dispatcher 延後執行以取得系統更新後的 highlight/SelectedIndex
        private void FontComboBox_PreviewKeyDown(object? sender, KeyEventArgs e)
        {
            if (_selectedTextBox == null) return;

            // 只處理會改變 highlight 的鍵
            if (e.Key == Key.Up || e.Key == Key.Down || e.Key == Key.Home || e.Key == Key.End ||
                e.Key == Key.PageUp || e.Key == Key.PageDown)
            {
                // 延後取得目前被 highlight/選中的項目（系統會先處理鍵盤導航）
                Dispatcher.BeginInvoke((Action)(() =>
                {
                    DependencyObject? focused = Keyboard.FocusedElement as DependencyObject;
                    var item = ItemsControl.ContainerFromElement(FontComboBox, focused) as ComboBoxItem;

                    if (item == null && FontComboBox.SelectedIndex >= 0)
                    {
                        item = FontComboBox.ItemContainerGenerator.ContainerFromIndex(FontComboBox.SelectedIndex) as ComboBoxItem;
                    }

                    if (item != null && !ReferenceEquals(item, _lastHoveredFontItem))
                    {
                        _lastHoveredFontItem = item;

                        if (!_isFontPreviewing)
                        {
                            _fontPreviewOriginalFamily = _selectedTextBox.FontFamily;
                            _isFontPreviewing = true;
                        }

                        if (item.Content is string fname)
                        {
                            try
                            {
                                _selectedTextBox.FontFamily = new FontFamily(fname);
                                AdjustTextBoxToFit(_selectedTextBox);
                                UpdateBaselineFor(_selectedTextBox);
                            }
                            catch { }
                        }
                    }
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        private void RestoreFontAfterPreview()
        {
            if (_selectedTextBox == null) return;
            if (_isFontPreviewing && _fontPreviewOriginalFamily != null)
            {
                _selectedTextBox.FontFamily = _fontPreviewOriginalFamily;
            }

            _isFontPreviewing = false;
            _fontPreviewOriginalFamily = null;
            AdjustTextBoxToFit(_selectedTextBox);
            UpdateBaselineFor(_selectedTextBox);
        }

        // Helpers
        private static double PtToWpf(double pt) => pt * 96.0 / 72.0;
        private static double WpfToPt(double wpf) => wpf * 72.0 / 96.0;
        private static double Clamp01(double v) => Math.Max(0, Math.Min(1, v));

        // 新增：mm -> WPF units (96 DPI)
        private static double MmToWpf(double mm) => mm * 96.0 / 25.4;

        // 判斷目前焦點是否位於屬性面板（避免在切到下拉或屬性控制項時取消選取）
        private bool IsFocusOnPropertyPanel(DependencyObject? focused)
        {
            if (focused == null) return false;

            // 若焦點是 FontComboBox 或其子項（例如 ComboBoxItem），視為屬性面板內
            if (FindAncestor<ComboBox>(focused) == FontComboBox) return true;

            // 直接常用的右側控制項也視為屬性面板
            if (ReferenceEquals(focused, ContentTextBox) ||
                ReferenceEquals(focused, FontComboBox) ||
                ReferenceEquals(focused, FontSizeComboBox) ||
                ReferenceEquals(focused, RTextBox) ||
                ReferenceEquals(focused, GTextBox) ||
                ReferenceEquals(focused, BTextBox))
            {
                return true;
            }

            return false;
        }

        // PageButton 點擊：切換顯示 Page 屬性面板
        private void PageButton_Click(object sender, RoutedEventArgs e)
        {
            if (PagePropertiesPanel.Visibility == Visibility.Visible)
            {
                PagePropertiesPanel.Visibility = Visibility.Collapsed;
                StatusTextBlock.Text = "Ready";
            }
            else
            {
                PagePropertiesPanel.Visibility = Visibility.Visible;
                StatusTextBlock.Text = "建立頁面 - 輸入寬高 (mm)";
                // 將焦點放到寬度輸入，方便使用者輸入
                PageWidthMmTextBox.Focus();
                PageWidthMmTextBox.SelectAll();
            }
        }

        // 確認建立頁面按鈕處理：解析 mm，建立頁面矩形
        private void ConfirmCreatePageButton_Click(object sender, RoutedEventArgs e)
        {
            // 解析輸入（使用當地格式）
            if (!double.TryParse(PageWidthMmTextBox.Text?.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var widthMm) ||
                !double.TryParse(PageHeightMmTextBox.Text?.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var heightMm))
            {
                MessageBox.Show(this, "請輸入有效的寬度與高度（數字，單位：mm）", "輸入錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (widthMm <= 0 || heightMm <= 0)
            {
                MessageBox.Show(this, "寬度與高度需大於 0", "輸入錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 移除舊的頁面（如果有）
            if (_pageRectangle != null)
            {
                try { EditCanvas.Children.Remove(_pageRectangle); } catch { }
                _pageRectangle = null;
            }

            double w = MmToWpf(widthMm);
            double h = MmToWpf(heightMm);

            var rect = new Rectangle
            {
                Width = w,
                Height = h,
                Fill = Brushes.White,
                Stroke = Brushes.LightGray,
                StrokeThickness = 1,
                RadiusX = 0,
                RadiusY = 0,
                SnapsToDevicePixels = true,
                // 不攔截滑鼠事件，讓上層物件可以處理互動
                IsHitTestVisible = false
            };

            // 將頁面放在畫布底層
            Panel.SetZIndex(rect, -1000);

            // 計算預設放置位置：置中（若畫布太小則給 10,10）
            double left = Math.Max(10, (EditCanvas.ActualWidth - w) / 2.0);
            double top = Math.Max(10, (EditCanvas.ActualHeight - h) / 2.0);

            // 若 ActualWidth/Height 為 0（尚未量測），使用 MinWidth/MinHeight 估算
            if (double.IsNaN(EditCanvas.ActualWidth) || EditCanvas.ActualWidth <= 0)
            {
                left = 10;
            }
            if (double.IsNaN(EditCanvas.ActualHeight) || EditCanvas.ActualHeight <= 0)
            {
                top = 10;
            }

            Canvas.SetLeft(rect, left);
            Canvas.SetTop(rect, top);

            EditCanvas.Children.Add(rect);
            _pageRectangle = rect;

            // 隱藏屬性面板並更新狀態
            PagePropertiesPanel.Visibility = Visibility.Collapsed;
            StatusTextBlock.Text = $"已建立頁面：{widthMm}mm × {heightMm}mm";

            // 確保畫布取得焦點以便後續操作
            EditCanvas.Focus();
        }

        // 計算 TextBox 依目前文字與字型設定的緊密內容尺寸（不含 Padding/Border）...
        private static Size MeasureTextBoxTightSize(TextBox tb, double extraLetterSpacingPx = 0.0)
        {
            if (tb == null) return new Size(0, 0);

            var dpi = VisualTreeHelper.GetDpi(tb);
            var pixelsPerDip = dpi.PixelsPerDip;

            var typeface = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);

            var formatted = new FormattedText(
                tb.Text ?? string.Empty,
                CultureInfo.CurrentCulture,
                tb.FlowDirection,
                typeface,
                tb.FontSize,
                Brushes.Black,
                pixelsPerDip)
            {
                // single-line 控制：若 AcceptsReturn 為 false，我們只量 single line
                MaxLineCount = tb.AcceptsReturn ? int.MaxValue : 1,
                Trimming = TextTrimming.None
            };

            // 寬度：包含 trailing whitespace（模擬 TextBox 顯示行為）
            double textWidth = formatted.WidthIncludingTrailingWhitespace;
            double textHeight = formatted.Height; // 包含 line height

            // 若有額外字間距（像素），將影響整體寬度（簡單模擬：字間距 * (count-1)）
            if (extraLetterSpacingPx != 0.0 && !string.IsNullOrEmpty(tb.Text))
            {
                int glyphCount = Math.Max(0, tb.Text.Length - 1);
                textWidth += glyphCount * extraLetterSpacingPx;
            }

            // 加回 Padding 與 BorderThickness
            var totalWidth = textWidth + tb.Padding.Left + tb.Padding.Right + tb.BorderThickness.Left + tb.BorderThickness.Right;
            var totalHeight = textHeight + tb.Padding.Top + tb.Padding.Bottom + tb.BorderThickness.Top + tb.BorderThickness.Bottom;

            // 若希望也考慮 MinWidth/MinHeight，可選擇取 max
            totalWidth = Math.Max(totalWidth, tb.MinWidth);
            totalHeight = Math.Max(totalHeight, tb.MinHeight);

            // 為避免最後一個字被裁切：做 device-pixel 對齊並額外保留 1 device pixel 作為緩衝
            // 先轉成 device pixels（以 DpiScaleX/Y），向上取整再加 1，再回算回 WPF units
            double devicePixelsW = totalWidth * dpi.DpiScaleX;
            double devicePixelsH = totalHeight * dpi.DpiScaleY;

            devicePixelsW = Math.Ceiling(devicePixelsW) + 5.0; // +1 device pixel 緩衝
            devicePixelsH = Math.Ceiling(devicePixelsH) + 1.0;

            totalWidth = devicePixelsW / dpi.DpiScaleX;
            totalHeight = devicePixelsH / dpi.DpiScaleY;

            return new Size(totalWidth, totalHeight);
        }

        // 將 TextBox 大小調整為緊貼文字內容（包含 Padding/Borde）...
        private void AdjustTextBoxToFit(TextBox tb, double extraLetterSpacingPx = 0.0)
        {
            if (tb == null) return;
            var size = MeasureTextBoxTightSize(tb, extraLetterSpacingPx);

            // 因為 Canvas 直接使用 Width/Height 決定大小，直接設定即可
            tb.Width = size.Width;
            tb.Height = size.Height;

            // 更新 baseline（若目前有 baseline 為該 textbox）
            UpdateBaselineFor(tb);
        }

        // 顯示 baseline（會移除既有 baseline，再建立新的）
        private void ShowBaselineFor(TextBox tb)
        {
            RemoveBaseline();

            if (tb == null) return;

            _baselineLine = new Line
            {
                Stroke = Brushes.DodgerBlue,
                StrokeThickness = 1.0,
                SnapsToDevicePixels = true,
                Tag = tb
            };

            // 置於最上層（或視需要調整）
            Panel.SetZIndex(_baselineLine, 1000);

            EditCanvas.Children.Add(_baselineLine);

            UpdateBaselineFor(tb);
        }

        // 移除 baseline
        private void RemoveBaseline()
        {
            if (_baselineLine is not null)
            {
                try { EditCanvas.Children.Remove(_baselineLine); } catch { }
                _baselineLine = null;
            }
        }

        // 更新某个 TextBox 的 baseline 線條位置（若當前有 baseline）；以該 TextBox 的 Font/Size/Padding/Border 計算
        private void UpdateBaselineFor(TextBox? tb)
        {
            if (_baselineLine == null || tb == null) return;
            if (!ReferenceEquals(_baselineLine.Tag, tb)) return;

            // 取得位置（若 NaN 則視為 0）
            var left = Canvas.GetLeft(tb);
            var top = Canvas.GetTop(tb);
            if (double.IsNaN(left)) left = 0;
            if (double.IsNaN(top)) top = 0;

            // 計算 baseline 與畫布座標
            double baselineOffset = ComputeBaselineOffset(tb); // offset 從 TextBox 上緣開始
            double baselineY = top + baselineOffset;

            // 使用可調整的 padding 決定線段左右延伸長度
            if (_baselineLine != null)
            {
                _baselineLine.X1 = left - _baselineHorizontalPadding;
                _baselineLine.X2 = left + tb.Width + _baselineHorizontalPadding;
                _baselineLine.Y1 = baselineY;
                _baselineLine.Y2 = baselineY;
            }
        }

        // 計算 TextBox 內 baseline 相對於 TextBox 上緣的 offset（包含 Border.Top 和 Padding.Top）
        private static double ComputeBaselineOffset(TextBox tb)
        {
            if (tb == null) return 0.0;

            var dpi = VisualTreeHelper.GetDpi(tb);
            var pixelsPerDip = dpi.PixelsPerDip;
            var typeface = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);

            // 若文字為空，使用佔位字元以取得正確的 baseline metric（不影響位置計算）
            var textForMetric = string.IsNullOrEmpty(tb.Text) ? "X" : tb.Text;

            var formatted = new FormattedText(
                textForMetric,
                CultureInfo.CurrentCulture,
                tb.FlowDirection,
                typeface,
                tb.FontSize,
                Brushes.Black,
                pixelsPerDip)
            {
                MaxLineCount = tb.AcceptsReturn ? int.MaxValue : 1,
                Trimming = TextTrimming.None
            };

            // Baseline 是從 formatted 的頂端到基線的距離（WPF units）
            double baselineFromFormattedTop = formatted.Baseline;

            // 若 BorderBrush 為透明，視為沒有邊框（避免 baseline 因透明 border 的 thickness 偏移）
            double borderTop = tb.BorderThickness.Top;
            if (tb.BorderBrush is SolidColorBrush sb && sb.Color.A == 0)
            {
                borderTop = 0.0;
            }

            // 加上 Border + Padding 的 top 偏移
            double offset = borderTop + tb.Padding.Top + baselineFromFormattedTop;
            return offset;
        }

        // 往上搜尋符合型別的祖先節點
        private static T? FindAncestor<T>(DependencyObject? start) where T : DependencyObject
        {
            var current = start;
            while (current != null)
            {
                if (current is T match) return match;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        // 請將此方法加入 MainWindow 類別內（建議放在 private methods 區段）
        private void EnablePropertyControls(bool enabled)
        {
            ContentTextBox.IsEnabled = enabled;
            FontComboBox.IsEnabled = enabled;
            FontSizeComboBox.IsEnabled = enabled;
            RTextBox.IsEnabled = enabled;
            GTextBox.IsEnabled = enabled;
            BTextBox.IsEnabled = enabled;
            ColorInputTextBox.IsEnabled = enabled;
        }
    }
}