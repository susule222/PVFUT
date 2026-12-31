using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PvfCode;
using PvfCode.Models.Pvf;
using Binding = System.Windows.Data.Binding;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using Cursors = System.Windows.Input.Cursors;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;
using DragDrop = System.Windows.DragDrop;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListBox = System.Windows.Controls.ListBox;
using MessageBox = System.Windows.MessageBox;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;
using TabControl = System.Windows.Controls.TabControl;
using TabItem = System.Windows.Controls.TabItem;
using TextBox = System.Windows.Controls.TextBox;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace PvfUtility.SpeedOpt;

/// <summary>
/// In-game DNF 100+/115 styled NPC Shop Designer with drag-and-drop card reordering,
/// built-in Equipment/Stackable Item Palette (Chinese name & code search),
/// horizontal [tab] strip, [category entry] sub-category pills, and quick visual price/material editing.
/// </summary>
public sealed class Shop100EditorPanel : DockPanel
{
    private const string DragShopCardFormat = "PvfUtility.Shop100.CardDrag";
    private const string DragPaletteFormat = "PvfUtility.Shop100.PaletteDrag";

    private sealed record ShopCardDragPayload(ShopItem Item);
    private sealed record PaletteDragPayload(int ItemCode);
    private sealed record MoveTargetRow(int Ordinal, string Title);

    private sealed class TabGroup
    {
        public string TabName { get; init; }
        public List<ShopList> Lists { get; } = new();
    }

    private sealed class FieldRow
    {
        public ShopField Field { get; }
        public string Path => Field.Path;
        public string Type => Field.Token.Type switch
        {
            2 => "整数",
            4 => "小数",
            7 => "字符串",
            8 => "字符串",
            9 => "引用",
            _ => $"类型 {Field.Token.Type}"
        };
        public string Display { get; }

        public FieldRow(ShopField field, PvfPack group)
        {
            Field = field;
            var tok = field.Token;
            if (tok.Type == 9)
                Display = $"{tok.Value} · {Shop100Bridge.ResolveStringLink(group, tok.Value)}";
            else if (tok.Type == 2 && IsItemCodeField(field))
                Display = $"{tok.DisplayValue} · {Shop100Bridge.ResolveItemName(group, tok.Value)}";
            else
                Display = tok.DisplayValue;
        }

        private static bool IsItemCodeField(ShopField f)
        {
            if (string.Equals(f.RawTag, "[index]", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(f.RawTag, "[item list]", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(f.RawTag, "[replace refund purchase item]", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(f.RawTag, "[need material]", StringComparison.OrdinalIgnoreCase) && (f.IndexInTag % 2 == 0))
                return true;
            return false;
        }
    }

    // DNF 100+ Dark RPG Palette Brushes (frozen for zero-GC rendering)
    private static readonly Brush BgShop = FreezeBrush(0x14, 0x15, 0x1B);
    private static readonly Brush BgHeader = FreezeBrush(0x1D, 0x1E, 0x26);
    private static readonly Brush BgToolbar = FreezeBrush(0x19, 0x1A, 0x22);
    private static readonly Brush BgCard = FreezeBrush(0x1E, 0x20, 0x2A);
    private static readonly Brush BgCardHover = FreezeBrush(0x27, 0x2A, 0x38);
    private static readonly Brush BgCardSelected = FreezeBrush(0x2E, 0x27, 0x1B);
    private static readonly Brush BgSlot = FreezeBrush(0x11, 0x12, 0x17);
    private static readonly Brush BgTabActive = FreezeBrush(0x2F, 0x27, 0x19);
    private static readonly Brush BgTabInactive = FreezeBrush(0x1A, 0x1C, 0x24);
    private static readonly Brush BgPillActive = FreezeBrush(0x3D, 0x31, 0x1E);
    private static readonly Brush BgPillInactive = FreezeBrush(0x1E, 0x20, 0x28);
    private static readonly Brush BorderGoldOuter = FreezeBrush(0x70, 0x5A, 0x36);
    private static readonly Brush BorderGoldLine = FreezeBrush(0x52, 0x42, 0x28);
    private static readonly Brush BorderGoldActive = FreezeBrush(0xE0, 0xB8, 0x6A);
    private static readonly Brush BorderCardIdle = FreezeBrush(0x32, 0x35, 0x44);
    private static readonly Brush BorderDropTarget = FreezeBrush(0x4F, 0xC3, 0xF7);
    private static readonly Brush TextGoldTitle = FreezeBrush(0xF6, 0xDF, 0xA8);
    private static readonly Brush TextMuted = FreezeBrush(0x9A, 0x9F, 0xB0);
    private static readonly Brush TextDim = FreezeBrush(0x70, 0x76, 0x86);
    private static readonly Brush TextMaterial = FreezeBrush(0x9B, 0xE3, 0xB6);
    private static readonly Brush TextPrice = FreezeBrush(0xF0, 0xC6, 0x5A);
    private static readonly Brush TextBadgeBlue = FreezeBrush(0x8C, 0xC4, 0xFF);
    private static readonly Brush BgDirtyApply = FreezeBrush(0x3E, 0x5A, 0x2B);
    private static readonly Brush BgBadge115 = FreezeBrush(0x25, 0x48, 0x3A);
    private static readonly Brush BgBadge100 = FreezeBrush(0x26, 0x38, 0x54);
    private static readonly Brush BgBadgeLegacy = FreezeBrush(0x4A, 0x36, 0x28);

    private static SolidColorBrush FreezeBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private readonly Window _owner;
    private readonly object _vm;
    private readonly Action _revealModern;
    private readonly Action _revealLegacy;

    // Left pane: Shop List + Item Palette
    private readonly TextBox _search = new() { ToolTip = "筛选商店文件路径", Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 0, 0, 4) };
    private readonly ListBox _files = new();
    private readonly TextBox _paletteSearch = new() { ToolTip = "输入中文物品名、代码或路径关键字", Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 0, 4, 0) };
    private readonly ListBox _paletteList = new() { Background = BgShop, BorderBrush = BorderCardIdle, BorderThickness = new Thickness(1) };
    private readonly TextBlock _paletteStatus = new() { FontSize = 11, Foreground = Brushes.Gray, Margin = new Thickness(2, 3, 2, 2) };
    private string _paletteCategory = "all";
    private Button _btnCatAll, _btnCatStk, _btnCatEqu;
    private Point _paletteDragStart;
    private int _paletteDragCode = -1;

    // Center pane: In-Game Shop View
    private readonly TextBlock _titleNpc = new() { FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextGoldTitle, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _formatBadge = new() { CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _formatBadgeText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly TextBlock _titleSub = new() { FontSize = 11.5, Foreground = TextMuted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
    private readonly Button _btnApply;
    private readonly ComboBox _moveTargetCombo = new() { MinWidth = 120, MaxWidth = 190, Height = 24, FontSize = 11.5, DisplayMemberPath = "Title", VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 4, 0) };
    private readonly WrapPanel _tabStrip = new() { Margin = new Thickness(8, 6, 8, 2) };
    private readonly WrapPanel _catStrip = new() { Margin = new Thickness(8, 2, 8, 6), Visibility = Visibility.Collapsed };
    private readonly UniformGrid _cardGrid = new() { Columns = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 4, 8, 4) };
    private readonly TextBlock _emptyListHint = new() { Text = "当前分页暂无商品，可从左侧「物品库」拖入或点击「+ 空位」新增。", Foreground = TextDim, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 24, 12, 16), Visibility = Visibility.Collapsed };
    private readonly Border _bottomDropZone;
    private readonly ScrollViewer _gridScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private int _gridColumns = 2;
    private Button _btnCol2, _btnCol3, _btnCol1;
    private Button _btnToggleLeft, _btnToggleRight;
    private ColumnDefinition _colLeft, _colSp1, _colSp2, _colRight;
    private bool _leftCollapsed, _rightCollapsed;
    private double _savedLeftWidth = 235, _savedRightWidth = 285;
    private Point _cardDragStart;
    private ShopItem _cardDragItem;

    // Right pane: Quick Visual Editor + Raw Fields
    private readonly Border _selIconFrame = new() { Width = 44, Height = 44, Background = BgSlot, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Image _selIcon = new() { Width = 36, Height = 36, Stretch = Stretch.Uniform };
    private readonly TextBlock _selName = new() { FontSize = 13.5, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _selSub = new() { FontSize = 11, Foreground = Brushes.Gray, Margin = new Thickness(0, 2, 0, 0) };

    private readonly TextBox _qCode = new() { MinWidth = 90, Padding = new Thickness(3, 2, 3, 2) };
    private readonly Border _effectiveCostBox = new() { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 6, 8, 6), Background = FreezeBrush(0x18, 0x1A, 0x22), BorderBrush = FreezeBrush(0x5C, 0x4A, 0x2E), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
    private readonly StackPanel _effectiveCostContent = new();
    private readonly Border _quick115Box = new() { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(6), BorderBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) };
    private readonly TextBlock _quickSourceCaption = new() { FontSize = 10.5, Foreground = Brushes.SlateGray, Margin = new Thickness(0, 0, 0, 3), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _quick115OnlyRows = new();
    private readonly Button _btnShpPriceOk, _btnShpPriceClr, _btnShpMatApply, _btnShpMatClr;
    private readonly TextBlock _quick115Hint = new() { FontSize = 11, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox _qPrice = new() { MinWidth = 70, Padding = new Thickness(3, 2, 3, 2) };
    private readonly TextBox _qAmount = new() { MinWidth = 70, Padding = new Thickness(3, 2, 3, 2) };
    private readonly TextBox _qLimit = new() { MinWidth = 70, Padding = new Thickness(3, 2, 3, 2) };
    private readonly TextBox _qMat1Code = new() { Width = 78, Padding = new Thickness(3, 2, 3, 2), AllowDrop = true, ToolTip = "输入材料代码，或从左侧「物品库」拖入物品" };
    private readonly TextBox _qMat1Cnt = new() { Width = 48, Padding = new Thickness(3, 2, 3, 2) };
    private readonly TextBlock _qMat1Name = new() { FontSize = 11, Foreground = Brushes.DarkSlateGray, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBox _qMat2Code = new() { Width = 78, Padding = new Thickness(3, 2, 3, 2), AllowDrop = true, ToolTip = "输入材料代码，或从左侧「物品库」拖入物品" };
    private readonly TextBox _qMat2Cnt = new() { Width = 48, Padding = new Thickness(3, 2, 3, 2) };
    private readonly TextBlock _qMat2Name = new() { FontSize = 11, Foreground = Brushes.DarkSlateGray, TextTrimming = TextTrimming.CharacterEllipsis };

    private readonly DataGrid _fields = new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = true,
        SelectionMode = DataGridSelectionMode.Single,
        EnableRowVirtualization = true,
        MinHeight = 120
    };
    private readonly TextBox _rawValue = new() { MinWidth = 100, Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 0, 4, 0) };
    private readonly Button _btnRawEdit, _btnRawRemove;
    private readonly ComboBox _optionalField = new() { MinWidth = 140, ItemsSource = Shop100Document.SupportedOptionalTags, SelectedIndex = 0, Margin = new Thickness(0, 2, 4, 2) };
    private readonly TextBox _optionalValue = new() { MinWidth = 100, ToolTip = "整数；材料按 ID 数量 成对填写", Padding = new Thickness(3, 2, 3, 2), Margin = new Thickness(0, 2, 0, 2) };
    private readonly Button _btnAddField;

    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 3, 6, 3), FontSize = 12 };

    // State
    private PvfFile _file;
    private PvfGroup _group;
    private PvfGroup _directoryPack;
    private byte[] _baseline = Array.Empty<byte>();
    private Shop100Document _doc;
    private string[] _paths = Array.Empty<string>();
    private List<TabGroup> _tabGroups = new();
    private int _activeTabGroupIdx = -1;
    private int _activeListOrdinal = -1;
    private ShopItem _selectedItem;
    private readonly Dictionary<ShopItem, Border> _cardBorders = new();

    private bool Dirty => _doc != null && _doc.IsValid && !_doc.ToBytes().AsSpan().SequenceEqual(_baseline);

    public Shop100EditorPanel(Window owner, object vm, Action revealModern, Action revealLegacy)
    {
        _owner = owner;
        _vm = vm;
        _revealModern = revealModern;
        _revealLegacy = revealLegacy;

        Margin = new Thickness(6);

        // Status bar at bottom
        var statusBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xD8, 0xDE)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = _status
        };
        DockPanel.SetDock(statusBorder, Dock.Bottom);
        Children.Add(statusBorder);

        var mainGrid = new Grid();
        _colLeft = new ColumnDefinition { Width = new GridLength(235), MinWidth = 170 };
        _colSp1 = new ColumnDefinition { Width = new GridLength(5) };
        _colSp2 = new ColumnDefinition { Width = new GridLength(5) };
        _colRight = new ColumnDefinition { Width = new GridLength(285), MinWidth = 235 };
        mainGrid.ColumnDefinitions.Add(_colLeft);
        mainGrid.ColumnDefinitions.Add(_colSp1);
        mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 420 });
        mainGrid.ColumnDefinitions.Add(_colSp2);
        mainGrid.ColumnDefinitions.Add(_colRight);
        Children.Add(mainGrid);

        // --- LEFT PANE: Tabs (商店列表 | 物品库) ---
        var leftTabs = new TabControl();
        Grid.SetColumn(leftTabs, 0);
        mainGrid.Children.Add(leftTabs);

        var shopListTab = new TabItem { Header = "商店列表" };
        var shopListDock = new DockPanel { Margin = new Thickness(4) };
        var openBtn = MakeButton("打开所选商店", OpenSelected);
        openBtn.Margin = new Thickness(0, 4, 0, 0);
        DockPanel.SetDock(openBtn, Dock.Bottom);
        shopListDock.Children.Add(openBtn);
        DockPanel.SetDock(_search, Dock.Top);
        shopListDock.Children.Add(_search);
        shopListDock.Children.Add(_files);
        shopListTab.Content = shopListDock;
        leftTabs.Items.Add(shopListTab);

        var paletteTab = new TabItem { Header = "物品库 (拖拽)" };
        var palDock = new DockPanel { Margin = new Thickness(4) };
        var palTop = new StackPanel();
        DockPanel.SetDock(palTop, Dock.Top);

        var catRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        _btnCatAll = MakeMiniToggle("全部", () => SetPaletteCategory("all"));
        _btnCatStk = MakeMiniToggle("消耗品/材料", () => SetPaletteCategory("stackable"));
        _btnCatEqu = MakeMiniToggle("装备", () => SetPaletteCategory("equipment"));
        catRow.Children.Add(_btnCatAll);
        catRow.Children.Add(_btnCatStk);
        catRow.Children.Add(_btnCatEqu);
        palTop.Children.Add(catRow);

        var palSearchRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var btnPalSearch = MakeButton("搜索", RefreshPalette);
        btnPalSearch.Margin = new Thickness(0);
        btnPalSearch.Padding = new Thickness(8, 2, 8, 2);
        DockPanel.SetDock(btnPalSearch, Dock.Right);
        palSearchRow.Children.Add(btnPalSearch);
        palSearchRow.Children.Add(_paletteSearch);
        palTop.Children.Add(palSearchRow);
        palTop.Children.Add(_paletteStatus);
        palDock.Children.Add(palTop);

        var btnPalAdd = MakeButton("+ 添加选中物品至当前页末尾", AddSelectedPaletteItem);
        btnPalAdd.Margin = new Thickness(0, 4, 0, 0);
        DockPanel.SetDock(btnPalAdd, Dock.Bottom);
        palDock.Children.Add(btnPalAdd);
        palDock.Children.Add(_paletteList);
        paletteTab.Content = palDock;
        leftTabs.Items.Add(paletteTab);

        leftTabs.SelectionChanged += (_, _) =>
        {
            if (leftTabs.SelectedItem == paletteTab && _paletteList.Items.Count == 0 && AppCore.ViewModelBase?.PVF != null)
                RefreshPalette();
        };

        // Splitters
        var sp1 = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, Cursor = Cursors.SizeWE };
        Grid.SetColumn(sp1, 1);
        mainGrid.Children.Add(sp1);
        var sp2 = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, Cursor = Cursors.SizeWE };
        Grid.SetColumn(sp2, 3);
        mainGrid.Children.Add(sp2);

        // --- CENTER PANE: Authentic DNF 100+ In-Game Shop Frame ---
        var shopFrame = new Border
        {
            Background = BgShop,
            BorderBrush = BorderGoldOuter,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(4)
        };
        Grid.SetColumn(shopFrame, 2);
        mainGrid.Children.Add(shopFrame);

        var shopDock = new DockPanel();
        shopFrame.Child = shopDock;

        // Top Gold Header Bar (2-col Grid prevents overlap with action buttons)
        var headerBorder = new Border
        {
            Background = BgHeader,
            BorderBrush = BorderGoldLine,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 7, 10, 7)
        };
        DockPanel.SetDock(headerBorder, Dock.Top);
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var headerLeft = new StackPanel { Margin = new Thickness(0, 0, 12, 0), ClipToBounds = true };
        var titleLine = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        titleLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleNpc.Text = "NPC 商店设计器 (100+)";
        Grid.SetColumn(_titleNpc, 0);
        titleLine.Children.Add(_titleNpc);
        _formatBadge.Background = BgBadge115;
        _formatBadge.Child = _formatBadgeText;
        _formatBadge.Visibility = Visibility.Collapsed;
        Grid.SetColumn(_formatBadge, 1);
        titleLine.Children.Add(_formatBadge);
        headerLeft.Children.Add(titleLine);
        _titleSub.Text = "请从左侧「商店列表」选择 .shp 文件，或在「物品库」中拖拽添加商品。";
        headerLeft.Children.Add(_titleSub);
        Grid.SetColumn(headerLeft, 0);
        headerGrid.Children.Add(headerLeft);

        var headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _btnApply = MakeDarkButton("应用修改", Apply);
        _btnApply.MinWidth = 72;
        _btnApply.Padding = new Thickness(10, 4, 10, 4);
        _btnApply.Margin = new Thickness(0, 0, 6, 0);
        headerRight.Children.Add(_btnApply);
        var btnReload = MakeDarkButton("重新载入", Reload);
        btnReload.MinWidth = 72;
        btnReload.Padding = new Thickness(10, 4, 10, 4);
        headerRight.Children.Add(btnReload);
        Grid.SetColumn(headerRight, 1);
        headerGrid.Children.Add(headerRight);

        headerBorder.Child = headerGrid;
        shopDock.Children.Add(headerBorder);

        // Arrangement Toolbar
        var arrangeBorder = new Border
        {
            Background = BgToolbar,
            BorderBrush = FreezeBrush(0x2A, 0x2C, 0x36),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(8, 5, 8, 5)
        };
        DockPanel.SetDock(arrangeBorder, Dock.Top);
        var arrangeBar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        _btnToggleLeft = MakeDarkButton("◀ 左栏", ToggleLeftPane, "收起/展开左侧商店列表与物品库");
        _btnToggleRight = MakeDarkButton("右栏 ▶", ToggleRightPane, "收起/展开右侧属性面板");
        arrangeBar.Children.Add(_btnToggleLeft);
        arrangeBar.Children.Add(new Border { Width = 1, Height = 18, Background = BorderGoldLine, Margin = new Thickness(4, 0, 6, 0) });

        arrangeBar.Children.Add(MakeDarkButton("← 前移", () => MoveSelectedBy(-1), "将选中商品向前移动一格 (Alt+←)"));
        arrangeBar.Children.Add(MakeDarkButton("→ 后移", () => MoveSelectedBy(1), "将选中商品向后移动一格 (Alt+→)"));
        arrangeBar.Children.Add(MakeDarkButton("置顶", MoveSelectedToTop, "移至当前分页首位"));
        arrangeBar.Children.Add(MakeDarkButton("置底", MoveSelectedToBottom, "移至当前分页末位"));
        arrangeBar.Children.Add(MakeDarkButton("复制", Clone, "复制商品及其全部字段 (Ctrl+D)"));
        arrangeBar.Children.Add(MakeDarkButton("+ 空位", Add, "在当前分页末尾新增空条目 (-1)"));
        arrangeBar.Children.Add(MakeDarkButton("删除", Delete, "删除选中商品 (Delete)"));

        arrangeBar.Children.Add(new Border { Width = 1, Height = 18, Background = BorderGoldLine, Margin = new Thickness(6, 0, 6, 0) });
        arrangeBar.Children.Add(new TextBlock { Text = "移至:", Foreground = TextMuted, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
        arrangeBar.Children.Add(_moveTargetCombo);
        arrangeBar.Children.Add(MakeDarkButton("移动", MoveSelectedToTargetList, "将选中商品移动到目标分页/分类"));

        arrangeBar.Children.Add(new Border { Width = 1, Height = 18, Background = BorderGoldLine, Margin = new Thickness(6, 0, 6, 0) });
        _btnCol2 = MakeDarkButton("2列", () => SetGridColumns(2), "游戏内默认 2 列卡片布局");
        _btnCol3 = MakeDarkButton("3列", () => SetGridColumns(3), "紧凑 3 列布局");
        _btnCol1 = MakeDarkButton("列表", () => SetGridColumns(1), "单列宽卡片布局");
        arrangeBar.Children.Add(_btnCol2);
        arrangeBar.Children.Add(_btnCol3);
        arrangeBar.Children.Add(_btnCol1);
        arrangeBar.Children.Add(new Border { Width = 1, Height = 18, Background = BorderGoldLine, Margin = new Thickness(6, 0, 6, 0) });
        arrangeBar.Children.Add(_btnToggleRight);
        arrangeBorder.Child = arrangeBar;
        shopDock.Children.Add(arrangeBorder);

        // Horizontal [tab] Strip + [category entry] Pill Bar
        var tabArea = new Border
        {
            Background = FreezeBrush(0x16, 0x17, 0x1F),
            BorderBrush = BorderGoldLine,
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        DockPanel.SetDock(tabArea, Dock.Top);
        var tabStack = new StackPanel();
        tabStack.Children.Add(_tabStrip);
        tabStack.Children.Add(_catStrip);
        tabArea.Child = tabStack;
        shopDock.Children.Add(tabArea);

        // Scrollable item grid + empty placeholder + bottom drop zone
        var gridStack = new StackPanel();
        gridStack.Children.Add(_cardGrid);
        gridStack.Children.Add(_emptyListHint);
        _bottomDropZone = new Border
        {
            Margin = new Thickness(8, 6, 8, 10),
            Padding = new Thickness(12, 12, 12, 12),
            Background = FreezeBrush(0x18, 0x1A, 0x22),
            BorderBrush = FreezeBrush(0x45, 0x49, 0x5A),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            AllowDrop = true,
            Child = new TextBlock
            {
                Text = "拖拽左侧「物品库」商品到任意卡片前插队，或拖到此处追加至当前页末尾；拖拽商店内卡片可直接调换顺序。",
                Foreground = TextDim,
                FontSize = 11.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            }
        };
        _bottomDropZone.DragOver += OnBottomDropZoneDragOver;
        _bottomDropZone.DragLeave += (_, _) => _bottomDropZone.BorderBrush = FreezeBrush(0x45, 0x49, 0x5A);
        _bottomDropZone.Drop += OnBottomDropZoneDrop;
        gridStack.Children.Add(_bottomDropZone);

        _gridScroll.Content = gridStack;
        _gridScroll.Focusable = true;
        _gridScroll.PreviewKeyDown += OnGridKeyDown;
        shopDock.Children.Add(_gridScroll);

        // --- RIGHT PANE: Visual Property Editor + Raw Token Inspector ---
        var rightBorder = new Border
        {
            Padding = new Thickness(8),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xD8, 0xDE)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Background = Brushes.White
        };
        Grid.SetColumn(rightBorder, 4);
        mainGrid.Children.Add(rightBorder);

        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 140 });
        rightBorder.Child = rightGrid;

        var topRightStack = new StackPanel();

        // Selected item header
        var selHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _selIconFrame.BorderBrush = BorderCardIdle;
        _selIconFrame.Child = _selIcon;
        DockPanel.SetDock(_selIconFrame, Dock.Left);
        selHeader.Children.Add(_selIconFrame);
        var selTextStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _selName.Text = "未选中商品";
        selTextStack.Children.Add(_selName);
        selTextStack.Children.Add(_selSub);
        selHeader.Children.Add(selTextStack);
        topRightStack.Children.Add(selHeader);

        // Quick visual editor stack
        var quickStack = new StackPanel();

        // Item code row
        var codeRow = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        codeRow.Children.Add(new TextBlock { Text = "商品代码:", Width = 64, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        var btnCodeApply = MakeSmallButton("修改", ApplyQuickCode);
        DockPanel.SetDock(btnCodeApply, Dock.Right);
        codeRow.Children.Add(btnCodeApply);
        codeRow.Children.Add(_qCode);
        quickStack.Children.Add(codeRow);

        // Effective purchase conditions dark RPG preview box
        _effectiveCostBox.Child = _effectiveCostContent;
        quickStack.Children.Add(_effectiveCostBox);

        // Quick cost editor box (supports BOTH .shp override in 115 AND direct .stk/.equ editing in 100/110/115!)
        var q115Stack = new StackPanel();
        q115Stack.Children.Add(new TextBlock { Text = "编辑价格与材料", FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 2) });
        q115Stack.Children.Add(_quickSourceCaption);

        var priceRow = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        priceRow.Children.Add(new TextBlock { Text = "金币价格:", Width = 60, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 });
        _btnShpPriceClr = MakeSmallButton("清覆", () => ApplyQuickSingleTag("[price]", string.Empty));
        _btnShpPriceClr.ToolTip = "清除商店 (.shp) 价格覆写，恢复物品文件默认值";
        _btnShpPriceClr.Margin = new Thickness(2, 0, 0, 0);
        DockPanel.SetDock(_btnShpPriceClr, Dock.Right);
        priceRow.Children.Add(_btnShpPriceClr);
        _btnShpPriceOk = MakeSmallButton("覆写", () => ApplyQuickSingleTag("[price]", _qPrice.Text));
        _btnShpPriceOk.ToolTip = "作为商店 (.shp) 覆写保存金币价格";
        _btnShpPriceOk.Margin = new Thickness(2, 0, 0, 0);
        DockPanel.SetDock(_btnShpPriceOk, Dock.Right);
        priceRow.Children.Add(_btnShpPriceOk);
        priceRow.Children.Add(_qPrice);
        q115Stack.Children.Add(priceRow);

        _quick115OnlyRows.Children.Add(MakeQuickIntRow("购买数量:", _qAmount, "[purchase amount]"));
        _quick115OnlyRows.Children.Add(MakeQuickIntRow("限购引用:", _qLimit, "[replace purchase limit]"));
        q115Stack.Children.Add(_quick115OnlyRows);

        q115Stack.Children.Add(new TextBlock { Text = "所需材料 (可拖入物品库道具):", FontSize = 11.5, Margin = new Thickness(0, 5, 0, 2) });
        q115Stack.Children.Add(MakeMaterialRow("材料1:", _qMat1Code, _qMat1Cnt, _qMat1Name));
        q115Stack.Children.Add(MakeMaterialRow("材料2:", _qMat2Code, _qMat2Cnt, _qMat2Name));
        var matBtnRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        _btnShpMatApply = MakeSmallButton("覆写商店(.shp)", ApplyQuickMaterials);
        _btnShpMatApply.ToolTip = "仅修改当前商店 .shp 文件中的 [need material] 覆写";
        _btnShpMatClr = MakeSmallButton("清覆写", ClearQuickMaterials);
        _btnShpMatClr.ToolTip = "移除商店 .shp 中的 [need material] 覆写，恢复物品文件默认值";
        var btnItemFileApply = MakeSmallButton("写入物品文件(.stk/.equ)", ApplyQuickToItemFile);
        btnItemFileApply.ToolTip = "直接修改该物品自身 .stk/.equ 文件中的 [price] 与 [need material]";
        matBtnRow.Children.Add(_btnShpMatApply);
        matBtnRow.Children.Add(_btnShpMatClr);
        matBtnRow.Children.Add(btnItemFileApply);
        q115Stack.Children.Add(matBtnRow);
        _quick115Box.Child = q115Stack;
        quickStack.Children.Add(_quick115Box);
        quickStack.Children.Add(_quick115Hint);
        topRightStack.Children.Add(quickStack);

        var topRightScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 460,
            Content = topRightStack
        };
        Grid.SetRow(topRightScroll, 0);
        rightGrid.Children.Add(topRightScroll);

        var rightDock = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var rawHeader = new TextBlock { Text = "原始字段明细 (高级)", FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 3) };
        DockPanel.SetDock(rawHeader, Dock.Top);
        rightDock.Children.Add(rawHeader);
        Grid.SetRow(rightDock, 1);
        rightGrid.Children.Add(rightDock);

        // Bottom raw optional field adder
        var optPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(optPanel, Dock.Bottom);
        var optRow = new DockPanel();
        _btnAddField = MakeSmallButton("添加字段", AddField);
        DockPanel.SetDock(_btnAddField, Dock.Right);
        optRow.Children.Add(_btnAddField);
        optRow.Children.Add(_optionalField);
        optPanel.Children.Add(optRow);
        optPanel.Children.Add(_optionalValue);
        rightDock.Children.Add(optPanel);

        // Raw field edit/remove row
        var rawEditRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(rawEditRow, Dock.Bottom);
        _btnRawRemove = MakeSmallButton("删字段", RemoveSelectedField);
        DockPanel.SetDock(_btnRawRemove, Dock.Right);
        rawEditRow.Children.Add(_btnRawRemove);
        _btnRawEdit = MakeSmallButton("改字段", EditRawField);
        DockPanel.SetDock(_btnRawEdit, Dock.Right);
        rawEditRow.Children.Add(_btnRawEdit);
        rawEditRow.Children.Add(_rawValue);
        rightDock.Children.Add(rawEditRow);

        _fields.Columns.Add(MakeColumn("字段", "Path", new DataGridLength(1, DataGridLengthUnitType.Star)));
        _fields.Columns.Add(MakeColumn("类型", "Type", 46));
        _fields.Columns.Add(MakeColumn("当前值", "Display", 125));
        rightDock.Children.Add(_fields);

        // Wire events
        _search.TextChanged += (_, _) => FilterFiles();
        _files.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(_files, d) is ListBoxItem)
                OpenSelected();
        };
        _paletteSearch.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) RefreshPalette();
        };
        _paletteList.PreviewMouseLeftButtonDown += OnPaletteMouseDown;
        _paletteList.PreviewMouseMove += OnPaletteMouseMove;
        _paletteList.MouseDoubleClick += (_, _) => AddSelectedPaletteItem();
        _fields.SelectionChanged += (_, _) => SelectRawField();

        _qMat1Code.TextChanged += (_, _) => UpdateMaterialPreview(_qMat1Code, _qMat1Name);
        _qMat2Code.TextChanged += (_, _) => UpdateMaterialPreview(_qMat2Code, _qMat2Name);
        AttachPaletteDropToCodeBox(_qMat1Code, _qMat1Cnt);
        AttachPaletteDropToCodeBox(_qMat2Code, _qMat2Cnt);

        SetPaletteCategory("all");
        SetGridColumns(2);
        UpdateDirtyVisual();

        Loaded += (_, _) => RefreshFiles();
        _owner.Activated += (_, _) =>
        {
            if (_directoryPack != AppCore.ViewModelBase?.PVF)
                RefreshFiles();
        };
    }

    private UIElement MakeQuickIntRow(string label, TextBox box, string tag)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(new TextBlock { Text = label, Width = 60, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 });
        var btnClr = MakeSmallButton("清", () => ApplyQuickSingleTag(tag, string.Empty));
        btnClr.Margin = new Thickness(2, 0, 0, 0);
        DockPanel.SetDock(btnClr, Dock.Right);
        row.Children.Add(btnClr);
        var btnOk = MakeSmallButton("改", () => ApplyQuickSingleTag(tag, box.Text));
        btnOk.Margin = new Thickness(2, 0, 0, 0);
        DockPanel.SetDock(btnOk, Dock.Right);
        row.Children.Add(btnOk);
        row.Children.Add(box);
        return row;
    }

    private UIElement MakeMaterialRow(string label, TextBox codeBox, TextBox cntBox, TextBlock nameBlock)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 1, 0, 2) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = label, Width = 42, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 });
        row.Children.Add(codeBox);
        row.Children.Add(new TextBlock { Text = " × ", VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 });
        row.Children.Add(cntBox);
        sp.Children.Add(row);
        nameBlock.Margin = new Thickness(42, 1, 0, 0);
        sp.Children.Add(nameBlock);
        return sp;
    }

    private static DataGridTextColumn MakeColumn(string title, string bindingPath, DataGridLength width)
        => new() { Header = title, Binding = new Binding(bindingPath), Width = width };

    private Button MakeButton(string text, Action action)
    {
        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 6, 0)
        };
        btn.Click += (_, _) => RunSafe(action);
        return btn;
    }

    private Button MakeSmallButton(string text, Action action)
    {
        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(2, 0, 2, 0),
            FontSize = 11.5
        };
        btn.Click += (_, _) => RunSafe(action);
        return btn;
    }

    private Button MakeDarkButton(string text, Action action, string tooltip = null)
    {
        var btn = new Button
        {
            Content = text,
            ToolTip = tooltip,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 1, 4, 1),
            FontSize = 11.5,
            Background = FreezeBrush(0x28, 0x2B, 0x36),
            Foreground = FreezeBrush(0xE8, 0xEA, 0xF0),
            BorderBrush = FreezeBrush(0x4A, 0x4E, 0x5E),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand
        };
        btn.Click += (_, _) => RunSafe(action);
        return btn;
    }

    private Button MakeMiniToggle(string text, Action action)
    {
        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 4, 0),
            FontSize = 11.5,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand
        };
        btn.Click += (_, _) => RunSafe(action);
        return btn;
    }

    private void RunSafe(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _status.Text = "未应用：" + ex.GetBaseException().Message;
        }
    }

    private void SetPaletteCategory(string cat)
    {
        _paletteCategory = cat;
        _btnCatAll.Background = cat == "all" ? FreezeBrush(0xD8, 0xE6, 0xFA) : Brushes.WhiteSmoke;
        _btnCatStk.Background = cat == "stackable" ? FreezeBrush(0xD8, 0xE6, 0xFA) : Brushes.WhiteSmoke;
        _btnCatEqu.Background = cat == "equipment" ? FreezeBrush(0xD8, 0xE6, 0xFA) : Brushes.WhiteSmoke;
        if (AppCore.ViewModelBase?.PVF != null && _paletteList.IsVisible)
            RefreshPalette();
    }

    private void ToggleLeftPane()
    {
        if (!_leftCollapsed)
        {
            _savedLeftWidth = _colLeft.ActualWidth > 100 ? _colLeft.ActualWidth : 235;
            _colLeft.MinWidth = 0;
            _colLeft.Width = new GridLength(0);
            _colSp1.Width = new GridLength(0);
            _leftCollapsed = true;
            _btnToggleLeft.Content = "左栏 ▶";
        }
        else
        {
            _colLeft.MinWidth = 170;
            _colLeft.Width = new GridLength(_savedLeftWidth);
            _colSp1.Width = new GridLength(5);
            _leftCollapsed = false;
            _btnToggleLeft.Content = "◀ 左栏";
        }
    }

    private void ToggleRightPane()
    {
        if (!_rightCollapsed)
        {
            _savedRightWidth = _colRight.ActualWidth > 100 ? _colRight.ActualWidth : 285;
            _colRight.MinWidth = 0;
            _colRight.Width = new GridLength(0);
            _colSp2.Width = new GridLength(0);
            _rightCollapsed = true;
            _btnToggleRight.Content = "◀ 右栏";
        }
        else
        {
            _colRight.MinWidth = 235;
            _colRight.Width = new GridLength(_savedRightWidth);
            _colSp2.Width = new GridLength(5);
            _rightCollapsed = false;
            _btnToggleRight.Content = "右栏 ▶";
        }
    }

    private void SetGridColumns(int cols)
    {
        _gridColumns = cols;
        _cardGrid.Columns = cols;
        _btnCol2.BorderBrush = cols == 2 ? BorderGoldActive : FreezeBrush(0x4A, 0x4E, 0x5E);
        _btnCol3.BorderBrush = cols == 3 ? BorderGoldActive : FreezeBrush(0x4A, 0x4E, 0x5E);
        _btnCol1.BorderBrush = cols == 1 ? BorderGoldActive : FreezeBrush(0x4A, 0x4E, 0x5E);
    }

    private void UpdateDirtyVisual()
    {
        bool dirty = Dirty;
        _btnApply.Content = dirty ? "应用修改 *" : "应用修改";
        _btnApply.Background = dirty ? BgDirtyApply : FreezeBrush(0x28, 0x2B, 0x36);
        _btnApply.BorderBrush = dirty ? FreezeBrush(0x8E, 0xC9, 0x62) : FreezeBrush(0x4A, 0x4E, 0x5E);
        _btnApply.Foreground = dirty ? Brushes.White : FreezeBrush(0xE8, 0xEA, 0xF0);
    }

    // --- Shop Directory ---
    private void RefreshFiles()
    {
        try
        {
            var pvf = AppCore.ViewModelBase?.PVF;
            if (pvf?.FileList == null)
            {
                _paths = Array.Empty<string>();
                _directoryPack = null;
                FilterFiles();
                return;
            }
            var list = new List<string>(1500);
            foreach (var kv in pvf.FileList)
            {
                string p = kv.Key;
                if (p.StartsWith("itemshop/", StringComparison.OrdinalIgnoreCase) &&
                    p.EndsWith(".shp", StringComparison.OrdinalIgnoreCase))
                    list.Add(p);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            _paths = list.ToArray();
            _directoryPack = pvf;
            FilterFiles();
        }
        catch (Exception ex)
        {
            _status.Text = "读取商店目录失败：" + ex.GetBaseException().Message;
        }
    }

    private void FilterFiles()
    {
        string kw = _search.Text.Trim();
        _files.ItemsSource = string.IsNullOrEmpty(kw)
            ? _paths
            : _paths.Where(p => p.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private void OpenSelected()
    {
        var pvf = AppCore.ViewModelBase?.PVF;
        if (_directoryPack != pvf)
        {
            RefreshFiles();
            _status.Text = "PVF 已切换，商店目录已更新，请重新选择商店。";
            return;
        }
        if (_files.SelectedItem is string key && pvf?.FileList != null && pvf.FileList.TryGetValue(key, out var f) && CanLeave())
            OpenCore(f, pvf);
    }

    private void Reload()
    {
        if (_file == null)
        {
            RefreshFiles();
            return;
        }
        if (!CanLeave())
            return;
        var pvf = AppCore.ViewModelBase?.PVF;
        if (_directoryPack != pvf)
            RefreshFiles();
        if (pvf?.FileList == null || !pvf.FileList.TryGetValue(_file.FileName, out var f))
            throw new InvalidOperationException("当前 PVF 中已不存在该商店，请从目录重新选择。");
        OpenCore(f, pvf);
    }

    public void Open(PvfFile f, PvfGroup p)
    {
        Reveal();
        if (!ReferenceEquals(_file, f) && CanLeave())
            OpenCore(f, p);
    }

    public void Reveal() => _revealModern();

    private void OpenCore(PvfFile f, PvfGroup p)
    {
        Shop100Bridge.EnsureShopCodesReady(p);
        byte[] data = Shop100Bridge.ReadFileBytes(f);
        var doc = Shop100Bridge.ParseDocument(data, p);
        var (npcId, npcName) = Shop100Bridge.ResolveNpcInfo(p, f);

        _file = f;
        _group = p;
        _baseline = data;
        _doc = doc;
        _selectedItem = null;

        _titleNpc.Text = npcId >= 0 ? $"{npcName} (NPC {npcId})" : System.IO.Path.GetFileNameWithoutExtension(f.FileName);
        _titleNpc.ToolTip = _titleNpc.Text;
        _formatBadge.Visibility = Visibility.Visible;
        _formatBadgeText.Text = Shop100Bridge.FormatBadge(doc.Format);
        _formatBadge.Background = doc.Format switch
        {
            ShopFormat.Modern115 => BgBadge115,
            ShopFormat.V100ItemList => BgBadge100,
            _ => BgBadgeLegacy
        };
        string warnDesc = doc.Warnings.Count > 0 ? $" · 警告 {doc.Warnings.Count}" : string.Empty;
        string shortName = System.IO.Path.GetFileName(f.FileName);
        _titleSub.Text = $"{shortName} · {doc.Lists.Count} 分页 · {doc.Items.Count} 商品{warnDesc}";
        _titleSub.ToolTip = f.FileName;

        bool is115 = doc.Format == ShopFormat.Modern115;
        bool editableCost = doc.Format == ShopFormat.Modern115 || doc.Format == ShopFormat.V100ItemList;
        _quick115Box.Visibility = editableCost ? Visibility.Visible : Visibility.Collapsed;
        _quick115OnlyRows.Visibility = is115 ? Visibility.Visible : Visibility.Collapsed;
        _btnShpPriceOk.Visibility = is115 ? Visibility.Visible : Visibility.Collapsed;
        _btnShpPriceClr.Visibility = is115 ? Visibility.Visible : Visibility.Collapsed;
        _btnShpMatApply.Visibility = is115 ? Visibility.Visible : Visibility.Collapsed;
        _btnShpMatClr.Visibility = is115 ? Visibility.Visible : Visibility.Collapsed;
        _quick115Hint.Visibility = editableCost ? Visibility.Collapsed : Visibility.Visible;
        _quick115Hint.Text = "当前格式不支持价格与材料编辑。";
        _optionalField.IsEnabled = is115;
        _optionalValue.IsEnabled = is115;
        _btnAddField.IsEnabled = is115;

        RebuildTabGroups(0, -1);
        UpdateDirtyVisual();

        if (doc.Format == ShopFormat.Legacy)
            _status.Text = "此文件使用传统商店布局（[sell item]），请在「传统商店布局」页编辑。";
        else if (!doc.IsValid)
            _status.Text = "此文件结构无法安全编辑：" + string.Join("；", doc.Errors.Take(4));
        else if (doc.Format == ShopFormat.V100EmptySellInfo)
            _status.Text = "此文件仅包含 [sell info]（无商品列表，可能为动态/分类商店）。";
        else if (doc.Warnings.Count > 0)
            _status.Text = $"已容错加载（{doc.Warnings[0]}）。可直接拖拽排序并无损保存。";
        else
            _status.Text = is115
                ? "游戏内视图已就绪：拖拽卡片可调换顺序，从左侧「物品库」拖入可直接插队添加，点击「应用修改」写回。"
                : "100/110 [item list] 商店已就绪：拖拽卡片可调换顺序，拖入左侧物品可增删改，保留所有分类标签。";
    }

    // --- Tab & Sub-Category Rendering ---
    private void RebuildTabGroups(int preferredListOrdinal, int preferredTabGroupIdx)
    {
        if (_doc != null && _group != null)
            Shop100Bridge.ResolveDisplayNames(_doc, _group);

        _tabGroups = new List<TabGroup>();
        if (_doc != null)
        {
            foreach (var list in _doc.Lists)
            {
                string tn = string.IsNullOrWhiteSpace(list.TabName) ? "默认商品页" : list.TabName;
                if (_tabGroups.Count == 0 || !string.Equals(_tabGroups[^1].TabName, tn, StringComparison.Ordinal))
                {
                    var tg = new TabGroup { TabName = tn };
                    tg.Lists.Add(list);
                    _tabGroups.Add(tg);
                }
                else
                {
                    _tabGroups[^1].Lists.Add(list);
                }
            }
        }

        // Update "移至分页" dropdown
        _moveTargetCombo.ItemsSource = _doc?.Lists
            .Select(l => new MoveTargetRow(
                l.Ordinal,
                $"{l.Ordinal + 1}. {l.TabName}" + (string.IsNullOrWhiteSpace(l.CategoryName) ? string.Empty : " / " + l.CategoryName) + $" ({l.Items.Count})"))
            .ToArray();

        // Pick active tab group & list ordinal
        int targetGroupIdx = -1;
        int targetOrdinal = -1;
        if (_tabGroups.Count > 0)
        {
            if (preferredListOrdinal >= 0)
            {
                for (int gi = 0; gi < _tabGroups.Count; gi++)
                {
                    if (_tabGroups[gi].Lists.Any(l => l.Ordinal == preferredListOrdinal))
                    {
                        targetGroupIdx = gi;
                        targetOrdinal = preferredListOrdinal;
                        break;
                    }
                }
            }
            if (targetGroupIdx < 0)
            {
                targetGroupIdx = preferredTabGroupIdx >= 0 ? Math.Clamp(preferredTabGroupIdx, 0, _tabGroups.Count - 1) : 0;
                targetOrdinal = _tabGroups[targetGroupIdx].Lists[0].Ordinal;
            }
        }

        _activeTabGroupIdx = targetGroupIdx;
        _activeListOrdinal = targetOrdinal;

        RenderTabStrip();
        RenderCategoryStrip();
        RenderCards();
    }

    private void RenderTabStrip()
    {
        _tabStrip.Children.Clear();
        for (int i = 0; i < _tabGroups.Count; i++)
        {
            int gi = i;
            var tg = _tabGroups[i];
            int totalItems = tg.Lists.Sum(l => l.Items.Count);
            bool active = gi == _activeTabGroupIdx;

            var btn = new Button
            {
                Content = $"{tg.TabName} ({totalItems})",
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 4, 4),
                FontSize = 12,
                FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                Background = active ? BgTabActive : BgTabInactive,
                Foreground = active ? TextGoldTitle : TextMuted,
                BorderBrush = active ? BorderGoldActive : FreezeBrush(0x38, 0x3C, 0x4B),
                BorderThickness = new Thickness(active ? 1.5 : 1),
                Cursor = Cursors.Hand
            };
            btn.Click += (_, _) =>
            {
                _activeTabGroupIdx = gi;
                _activeListOrdinal = _tabGroups[gi].Lists[0].Ordinal;
                _selectedItem = null;
                RenderTabStrip();
                RenderCategoryStrip();
                RenderCards();
            };
            _tabStrip.Children.Add(btn);
        }
    }

    private void RenderCategoryStrip()
    {
        _catStrip.Children.Clear();
        if (_activeTabGroupIdx < 0 || _activeTabGroupIdx >= _tabGroups.Count)
        {
            _catStrip.Visibility = Visibility.Collapsed;
            return;
        }
        var tg = _tabGroups[_activeTabGroupIdx];
        if (tg.Lists.Count <= 1 && string.IsNullOrWhiteSpace(tg.Lists[0].CategoryName))
        {
            _catStrip.Visibility = Visibility.Collapsed;
            return;
        }

        _catStrip.Visibility = Visibility.Visible;
        for (int i = 0; i < tg.Lists.Count; i++)
        {
            var list = tg.Lists[i];
            int ord = list.Ordinal;
            bool active = ord == _activeListOrdinal;
            string label = string.IsNullOrWhiteSpace(list.CategoryName) ? $"列表 {i + 1}" : list.CategoryName;

            var pill = new Button
            {
                Content = $"{label} ({list.Items.Count})",
                Padding = new Thickness(9, 2, 9, 2),
                Margin = new Thickness(0, 0, 4, 2),
                FontSize = 11.5,
                Background = active ? BgPillActive : BgPillInactive,
                Foreground = active ? TextGoldTitle : TextMuted,
                BorderBrush = active ? BorderGoldActive : FreezeBrush(0x35, 0x38, 0x46),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            pill.Click += (_, _) =>
            {
                _activeListOrdinal = ord;
                _selectedItem = null;
                RenderCategoryStrip();
                RenderCards();
            };
            _catStrip.Children.Add(pill);
        }
    }

    // --- In-Game Item Cards Grid ---
    private void RenderCards()
    {
        _cardGrid.Children.Clear();
        _cardBorders.Clear();

        var activeList = _doc?.Lists.FirstOrDefault(l => l.Ordinal == _activeListOrdinal);
        if (activeList == null || _group == null)
        {
            _emptyListHint.Visibility = Visibility.Collapsed;
            SelectCardItem(null);
            return;
        }

        _emptyListHint.Visibility = activeList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Preserve selection if still inside this list
        if (_selectedItem != null && !activeList.Items.Any(i => ReferenceEquals(i.Start, _selectedItem.Start)))
            _selectedItem = null;
        if (_selectedItem == null && activeList.Items.Count > 0)
            _selectedItem = activeList.Items[0];

        for (int idx = 0; idx < activeList.Items.Count; idx++)
        {
            var item = activeList.Items[idx];
            var card = BuildShopCard(item, idx);
            _cardGrid.Children.Add(card);
        }

        SelectCardItem(_selectedItem);
    }

    private Border BuildShopCard(ShopItem item, int indexInList)
    {
        int code = item.ItemCode ?? -1;
        var meta = Shop100Bridge.GetItemVisualMeta(_group, code);
        var rarityColor = Shop100Bridge.GetRarityColor(meta.Rarity);
        var rarityBrush = new SolidColorBrush(rarityColor);
        rarityBrush.Freeze();

        bool isSelected = _selectedItem != null && ReferenceEquals(_selectedItem.Start, item.Start);

        var shpMats = item.GetNeedMaterials();
        var effMats = shpMats.Count > 0 ? shpMats : meta.DefaultMaterials;
        bool matFromShp = shpMats.Count > 0;
        int? shpPrice = item.GetIntField("[price]");
        int? effPrice = shpPrice ?? meta.DefaultPrice;
        bool priceFromShp = shpPrice.HasValue;
        int? amount = item.GetIntField("[purchase amount]");
        int? limit = item.GetIntField("[replace purchase limit]");

        // Rich tooltip showing full effective price/materials/limit breakdown
        string tipText;
        if (code < 0)
        {
            tipText = $"#{indexInList + 1} 空位 (-1)";
        }
        else
        {
            var tipLines = new List<string>
            {
                $"#{indexInList + 1}  {meta.Name}",
                $"代码: {code}" + (item.SlotToken != null ? $"  ·  条目编号: {item.Slot}" : string.Empty)
            };
            if (effPrice.HasValue && (effPrice.Value > 0 || effMats.Count == 0))
                tipLines.Add($"金币价格: {effPrice.Value:N0} 金币（{(priceFromShp ? "商店覆写" : "物品文件")}）");
            if (effMats.Count > 0)
            {
                tipLines.Add($"所需材料（{(matFromShp ? "商店覆写" : "物品文件")}）:");
                foreach (var (mc, mn) in effMats)
                {
                    var mm = Shop100Bridge.GetItemVisualMeta(_group, mc);
                    tipLines.Add($"  • {mm.Name} ×{mn} (ID: {mc})");
                }
            }
            if (limit.HasValue)
                tipLines.Add($"限购引用: {limit.Value}");
            else if (!string.IsNullOrEmpty(meta.PurchaseLimitText))
                tipLines.Add($"限购: {meta.PurchaseLimitText}");
            if (amount.HasValue)
                tipLines.Add($"单次购买: {amount.Value}");
            tipLines.Add("提示: 可拖拽调换位置，右键查看更多操作");
            tipText = string.Join("\n", tipLines);
        }

        var card = new Border
        {
            Background = isSelected ? BgCardSelected : BgCard,
            BorderBrush = isSelected ? BorderGoldActive : BorderCardIdle,
            BorderThickness = new Thickness(isSelected ? 2 : 1),
            CornerRadius = new CornerRadius(4),
            MinHeight = 56,
            Margin = new Thickness(4),
            Padding = new Thickness(8, 6, 9, 6),
            AllowDrop = true,
            Cursor = Cursors.Hand,
            Tag = item,
            ToolTip = tipText
        };
        _cardBorders[item] = card;

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left: 38x38 beveled rarity-colored icon box + corner position badge
        var iconContainer = new Grid { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
        var iconFrame = new Border
        {
            Width = 38,
            Height = 38,
            Background = BgSlot,
            BorderBrush = code >= 0 ? rarityBrush : FreezeBrush(0x3A, 0x3D, 0x4A),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(3),
            Child = meta.Icon != null
                ? new Image { Source = meta.Icon, Width = 32, Height = 32, Stretch = Stretch.Uniform }
                : new TextBlock { Text = code < 0 ? "空" : "?", Foreground = TextDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 11 }
        };
        iconContainer.Children.Add(iconFrame);
        var posBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x0A, 0x0B, 0x10)),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(3, 0, 3, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = $"#{indexInList + 1}", FontSize = 9, Foreground = TextGoldTitle }
        };
        iconContainer.Children.Add(posBadge);
        Grid.SetColumn(iconContainer, 0);
        layout.Children.Add(iconContainer);

        // Right: Item Name + Cost/Material Line
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        var nameBlock = new TextBlock
        {
            Text = code < 0 ? "空位 (-1)" : meta.Name,
            Foreground = code < 0 ? TextDim : rarityBrush,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        info.Children.Add(nameBlock);

        var costLine = new WrapPanel { Margin = new Thickness(0, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        bool hasCostChip = false;
        if (effMats.Count > 0)
        {
            hasCostChip = true;
            foreach (var (matCode, matCnt) in effMats.Take(2))
            {
                var matMeta = Shop100Bridge.GetItemVisualMeta(_group, matCode);
                var matChip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 7, 1), VerticalAlignment = VerticalAlignment.Center };
                if (matMeta.Icon != null)
                {
                    matChip.Children.Add(new Image
                    {
                        Source = matMeta.Icon,
                        Width = 16,
                        Height = 16,
                        Margin = new Thickness(0, 0, 3, 0),
                        Stretch = Stretch.Uniform
                    });
                }
                string shortMat = matMeta.Name.Length > 8 ? matMeta.Name.Substring(0, 8) + "…" : matMeta.Name;
                matChip.Children.Add(new TextBlock
                {
                    Text = $"{shortMat} ×{matCnt}",
                    Foreground = matFromShp ? TextGoldTitle : TextMaterial,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                });
                costLine.Children.Add(matChip);
            }
            if (effMats.Count > 2)
                costLine.Children.Add(MakeChip($"+{effMats.Count - 2}种", TextMaterial));
            if (matFromShp)
                costLine.Children.Add(MakeChip("覆", TextPrice));
        }
        if (effPrice.HasValue && (effPrice.Value > 0 || (effMats.Count == 0 && priceFromShp)))
        {
            hasCostChip = true;
            costLine.Children.Add(new TextBlock
            {
                Text = $"{effPrice.Value:N0} 金币" + (priceFromShp ? " (覆)" : string.Empty),
                Foreground = TextPrice,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 7, 1),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        if (amount.HasValue)
        {
            hasCostChip = true;
            costLine.Children.Add(MakeChip($"单次:{amount.Value}", TextBadgeBlue));
        }
        if (limit.HasValue)
        {
            hasCostChip = true;
            costLine.Children.Add(MakeChip($"限购引:{limit.Value}", TextBadgeBlue));
        }
        else if (!string.IsNullOrEmpty(meta.PurchaseLimitText))
        {
            hasCostChip = true;
            costLine.Children.Add(MakeChip(meta.PurchaseLimitText, TextBadgeBlue));
        }
        if (!hasCostChip)
        {
            string slotHint = item.SlotToken != null ? $"  ·  槽:{item.Slot}" : string.Empty;
            costLine.Children.Add(new TextBlock
            {
                Text = $"ID: {code}{slotHint}",
                Foreground = TextDim,
                FontSize = 10.5
            });
        }

        info.Children.Add(costLine);
        Grid.SetColumn(info, 1);
        layout.Children.Add(info);
        card.Child = layout;

        // Hover & Selection
        card.MouseEnter += (_, _) =>
        {
            if (_selectedItem == null || !ReferenceEquals(_selectedItem.Start, item.Start))
                card.Background = BgCardHover;
        };
        card.MouseLeave += (_, _) =>
        {
            bool sel = _selectedItem != null && ReferenceEquals(_selectedItem.Start, item.Start);
            card.Background = sel ? BgCardSelected : BgCard;
        };

        // Drag source & Click selection
        card.MouseLeftButtonDown += (_, e) =>
        {
            _gridScroll.Focus();
            SelectCardItem(item);
            _cardDragStart = e.GetPosition(null);
            _cardDragItem = item;
        };
        card.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _cardDragItem == null)
                return;
            var diff = e.GetPosition(null) - _cardDragStart;
            if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
            {
                var dragItem = _cardDragItem;
                _cardDragItem = null;
                var data = new DataObject(DragShopCardFormat, new ShopCardDragPayload(dragItem));
                DragDrop.DoDragDrop(card, data, DragDropEffects.Move);
            }
        };

        // Drop target (reorder OR insert from palette)
        card.DragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(DragShopCardFormat) || e.Data.GetDataPresent(DragPaletteFormat))
            {
                e.Effects = e.Data.GetDataPresent(DragShopCardFormat) ? DragDropEffects.Move : DragDropEffects.Copy;
                card.BorderBrush = BorderDropTarget;
                card.BorderThickness = new Thickness(2);
                e.Handled = true;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        };
        card.DragLeave += (_, _) =>
        {
            bool sel = _selectedItem != null && ReferenceEquals(_selectedItem.Start, item.Start);
            card.BorderBrush = sel ? BorderGoldActive : BorderCardIdle;
            card.BorderThickness = new Thickness(sel ? 2 : 1);
        };
        card.Drop += (_, e) =>
        {
            bool sel = _selectedItem != null && ReferenceEquals(_selectedItem.Start, item.Start);
            card.BorderBrush = sel ? BorderGoldActive : BorderCardIdle;
            card.BorderThickness = new Thickness(sel ? 2 : 1);
            e.Handled = true;
            RunSafe(() => HandleDropOnCard(e, indexInList));
        };

        // Context menu
        var ctx = new ContextMenu();
        ctx.Items.Add(MakeMenuItem("← 向前移动", () => { SelectCardItem(item); MoveSelectedBy(-1); }));
        ctx.Items.Add(MakeMenuItem("→ 向后移动", () => { SelectCardItem(item); MoveSelectedBy(1); }));
        ctx.Items.Add(MakeMenuItem("移至最前", () => { SelectCardItem(item); MoveSelectedToTop(); }));
        ctx.Items.Add(MakeMenuItem("移至最后", () => { SelectCardItem(item); MoveSelectedToBottom(); }));
        ctx.Items.Add(new Separator());
        ctx.Items.Add(MakeMenuItem("复制商品", () => { SelectCardItem(item); Clone(); }));
        ctx.Items.Add(MakeMenuItem("删除商品", () => { SelectCardItem(item); Delete(); }));
        card.ContextMenu = ctx;

        return card;
    }

    private static MenuItem MakeMenuItem(string header, Action action)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => action();
        return mi;
    }

    private static Border MakeChip(string text, Brush fg) => new()
    {
        Background = FreezeBrush(0x25, 0x2F, 0x42),
        CornerRadius = new CornerRadius(2),
        Padding = new Thickness(4, 0, 4, 0),
        Margin = new Thickness(0, 0, 5, 1),
        Child = new TextBlock { Text = text, Foreground = fg, FontSize = 10.5 }
    };

    private void SelectCardItem(ShopItem item)
    {
        if (_selectedItem != null && _cardBorders.TryGetValue(_selectedItem, out var oldBorder))
        {
            oldBorder.Background = BgCard;
            oldBorder.BorderBrush = BorderCardIdle;
            oldBorder.BorderThickness = new Thickness(1);
        }

        _selectedItem = item;
        if (item != null && _cardBorders.TryGetValue(item, out var newBorder))
        {
            newBorder.Background = BgCardSelected;
            newBorder.BorderBrush = BorderGoldActive;
            newBorder.BorderThickness = new Thickness(2);
        }

        RefreshRightInspector();
    }

    // --- Drag & Drop Handlers ---
    private void HandleDropOnCard(DragEventArgs e, int targetIndex)
    {
        Ready();
        if (e.Data.GetData(DragShopCardFormat) is ShopCardDragPayload cardPayload)
        {
            var moved = _doc.MoveItem(cardPayload.Item, targetIndex);
            _selectedItem = moved;
            RenderCards();
            UpdateDirtyVisual();
            _status.Text = $"已移动到第 {targetIndex + 1} 位，点击「应用修改」写回。";
        }
        else if (e.Data.GetData(DragPaletteFormat) is PaletteDragPayload palPayload)
        {
            var inserted = _doc.InsertItemAt(_activeListOrdinal, targetIndex, NewSlot(), palPayload.ItemCode, t => Shop100Bridge.TagId(_group, t));
            _selectedItem = inserted;
            RebuildTabGroups(_activeListOrdinal, _activeTabGroupIdx);
            UpdateDirtyVisual();
            _status.Text = $"已插入物品 {palPayload.ItemCode} 到第 {targetIndex + 1} 位，点击「应用修改」写回。";
        }
    }

    private void OnBottomDropZoneDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DragShopCardFormat) || e.Data.GetDataPresent(DragPaletteFormat))
        {
            e.Effects = e.Data.GetDataPresent(DragShopCardFormat) ? DragDropEffects.Move : DragDropEffects.Copy;
            _bottomDropZone.BorderBrush = BorderDropTarget;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void OnBottomDropZoneDrop(object sender, DragEventArgs e)
    {
        _bottomDropZone.BorderBrush = FreezeBrush(0x45, 0x49, 0x5A);
        e.Handled = true;
        RunSafe(() =>
        {
            Ready();
            var activeList = _doc.Lists.FirstOrDefault(l => l.Ordinal == _activeListOrdinal);
            if (activeList == null) return;
            if (e.Data.GetData(DragShopCardFormat) is ShopCardDragPayload cardPayload)
            {
                var moved = _doc.MoveItem(cardPayload.Item, Math.Max(0, activeList.Items.Count - 1));
                _selectedItem = moved;
                RenderCards();
                UpdateDirtyVisual();
                _status.Text = "已移至当前分页末尾。";
            }
            else if (e.Data.GetData(DragPaletteFormat) is PaletteDragPayload palPayload)
            {
                var inserted = _doc.InsertItemAt(_activeListOrdinal, activeList.Items.Count, NewSlot(), palPayload.ItemCode, t => Shop100Bridge.TagId(_group, t));
                _selectedItem = inserted;
                RebuildTabGroups(_activeListOrdinal, _activeTabGroupIdx);
                UpdateDirtyVisual();
                _status.Text = $"已追加物品 {palPayload.ItemCode} 至当前分页末尾。";
            }
        });
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        if (_selectedItem == null || _doc == null) return;
        if (Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.Left)
        {
            e.Handled = true;
            RunSafe(() => MoveSelectedBy(-1));
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.Right)
        {
            e.Handled = true;
            RunSafe(() => MoveSelectedBy(1));
        }
        else if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            RunSafe(Delete);
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.D)
        {
            e.Handled = true;
            RunSafe(Clone);
        }
    }

    // --- Item Palette (Left Tab 2) ---
    private void RefreshPalette()
    {
        var pvf = AppCore.ViewModelBase?.PVF;
        if (pvf == null)
        {
            _paletteStatus.Text = "请先打开 PVF。";
            return;
        }
        string query = _paletteSearch.Text.Trim();
        var matches = Shop100Bridge.SearchItems(pvf, query, _paletteCategory, 60);
        _paletteList.Items.Clear();
        foreach (var m in matches)
        {
            var meta = Shop100Bridge.GetItemVisualMeta(pvf, m.Code);
            var rb = new SolidColorBrush(Shop100Bridge.GetRarityColor(meta.Rarity));
            rb.Freeze();

            var row = new DockPanel { Margin = new Thickness(2, 2, 2, 2), Tag = m.Code };
            var iconBox = new Border
            {
                Width = 30,
                Height = 30,
                Background = BgSlot,
                BorderBrush = rb,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 0, 6, 0),
                Child = meta.Icon != null
                    ? new Image { Source = meta.Icon, Width = 24, Height = 24, Stretch = Stretch.Uniform }
                    : null
            };
            DockPanel.SetDock(iconBox, Dock.Left);
            row.Children.Add(iconBox);
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(new TextBlock { Text = meta.Name, Foreground = rb, FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock { Text = $"ID: {m.Code}", Foreground = TextDim, FontSize = 10 });
            row.Children.Add(txt);

            _paletteList.Items.Add(new ListBoxItem
            {
                Content = row,
                Tag = m.Code,
                Background = BgCard,
                Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(0, 1, 0, 1),
                ToolTip = $"{meta.Name}\nID: {m.Code}\n路径: {m.Path}\n拖拽到商店网格或双击添加"
            });
        }
        _paletteStatus.Text = string.IsNullOrEmpty(query)
            ? $"浏览 {matches.Count} 项（可输入中文名或代码搜索）"
            : $"找到 {matches.Count} 项匹配 “{query}”";
    }

    private void OnPaletteMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d &&
            ItemsControl.ContainerFromElement(_paletteList, d) is ListBoxItem lbi &&
            lbi.Tag is int code)
        {
            _paletteDragStart = e.GetPosition(null);
            _paletteDragCode = code;
        }
        else
        {
            _paletteDragCode = -1;
        }
    }

    private void OnPaletteMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _paletteDragCode < 0)
            return;
        var diff = e.GetPosition(null) - _paletteDragStart;
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            int code = _paletteDragCode;
            _paletteDragCode = -1;
            var data = new DataObject(DragPaletteFormat, new PaletteDragPayload(code));
            DragDrop.DoDragDrop(_paletteList, data, DragDropEffects.Copy);
        }
    }

    private void AddSelectedPaletteItem()
    {
        if (_paletteList.SelectedItem is not ListBoxItem lbi || lbi.Tag is not int code)
            return;
        RunSafe(() =>
        {
            Ready();
            var activeList = _doc.Lists.FirstOrDefault(l => l.Ordinal == _activeListOrdinal);
            if (activeList == null) return;
            var added = _doc.InsertItemAt(_activeListOrdinal, activeList.Items.Count, NewSlot(), code, t => Shop100Bridge.TagId(_group, t));
            _selectedItem = added;
            RebuildTabGroups(_activeListOrdinal, _activeTabGroupIdx);
            UpdateDirtyVisual();
            _status.Text = $"已添加物品 {code} 至当前分页末尾。";
        });
    }

    // --- Right Inspector ---
    private void AttachPaletteDropToCodeBox(TextBox codeBox, TextBox cntBox)
    {
        codeBox.PreviewDragOver += (_, e) =>
        {
            if (e.Data.GetDataPresent(DragPaletteFormat))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        };
        codeBox.PreviewDrop += (_, e) =>
        {
            if (e.Data.GetData(DragPaletteFormat) is PaletteDragPayload palPayload)
            {
                e.Handled = true;
                codeBox.Text = palPayload.ItemCode.ToString(CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(cntBox.Text))
                    cntBox.Text = "1";
                _status.Text = $"已填入材料代码 {palPayload.ItemCode}（{Shop100Bridge.ResolveItemName(_group, palPayload.ItemCode)}），点击「覆写商店(.shp)」或「写入物品文件(.stk/.equ)」保存。";
            }
        };
    }

    private void RenderEffectiveCostBox(ShopItem item, Shop100Bridge.ItemVisualMeta meta)
    {
        _effectiveCostContent.Children.Clear();
        _effectiveCostContent.Children.Add(new TextBlock
        {
            Text = "当前生效购买条件",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = TextGoldTitle,
            Margin = new Thickness(0, 0, 0, 4)
        });

        if (item == null || meta == null || (item.ItemCode ?? -1) < 0)
        {
            _effectiveCostContent.Children.Add(new TextBlock { Text = "未选中有效商品", FontSize = 11, Foreground = TextDim });
            return;
        }

        var shpMats = item.GetNeedMaterials();
        var effMats = shpMats.Count > 0 ? shpMats : meta.DefaultMaterials;
        bool matFromShp = shpMats.Count > 0;
        int? shpPrice = item.GetIntField("[price]");
        int? effPrice = shpPrice ?? meta.DefaultPrice;
        bool priceFromShp = shpPrice.HasValue;
        int? amount = item.GetIntField("[purchase amount]");
        int? limit = item.GetIntField("[replace purchase limit]");

        bool anyShown = false;

        if (effPrice.HasValue && (effPrice.Value > 0 || (effMats.Count == 0 && priceFromShp)))
        {
            anyShown = true;
            var pr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 3) };
            pr.Children.Add(new TextBlock { Text = "金币: ", FontSize = 11.5, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center });
            pr.Children.Add(new TextBlock { Text = $"{effPrice.Value:N0} 金币", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = TextPrice, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            pr.Children.Add(MakeChip(priceFromShp ? "商店覆写" : "物品文件", priceFromShp ? TextGoldTitle : TextMuted));
            _effectiveCostContent.Children.Add(pr);
        }

        if (effMats.Count > 0)
        {
            anyShown = true;
            var matHdr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 3) };
            matHdr.Children.Add(new TextBlock { Text = "所需材料:", FontSize = 11.5, Foreground = TextMuted, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            matHdr.Children.Add(MakeChip(matFromShp ? "商店覆写" : "物品文件", matFromShp ? TextGoldTitle : TextMuted));
            _effectiveCostContent.Children.Add(matHdr);

            foreach (var (matCode, matCnt) in effMats)
            {
                var mm = Shop100Bridge.GetItemVisualMeta(_group, matCode);
                var rb = new SolidColorBrush(Shop100Bridge.GetRarityColor(mm.Rarity));
                rb.Freeze();

                var mr = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var ib = new Border
                {
                    Width = 24,
                    Height = 24,
                    Background = BgSlot,
                    BorderBrush = rb,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(0, 0, 6, 0),
                    Child = mm.Icon != null
                        ? new Image { Source = mm.Icon, Width = 20, Height = 20, Stretch = Stretch.Uniform }
                        : new TextBlock { Text = "?", FontSize = 10, Foreground = TextDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                };
                DockPanel.SetDock(ib, Dock.Left);
                mr.Children.Add(ib);

                var cntTb = new TextBlock
                {
                    Text = $"×{matCnt}",
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Foreground = TextMaterial,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                DockPanel.SetDock(cntTb, Dock.Right);
                mr.Children.Add(cntTb);

                var nt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                nt.Children.Add(new TextBlock { Text = mm.Name, FontSize = 11.5, Foreground = rb, TextTrimming = TextTrimming.CharacterEllipsis });
                nt.Children.Add(new TextBlock { Text = $"ID: {matCode}", FontSize = 9.5, Foreground = TextDim });
                mr.Children.Add(nt);
                _effectiveCostContent.Children.Add(mr);
            }
        }

        if (meta.AlternativeMaterials.Count > 0)
        {
            anyShown = true;
            var altNames = meta.AlternativeMaterials.Take(3).Select(c => Shop100Bridge.ResolveItemName(_group, c));
            _effectiveCostContent.Children.Add(new TextBlock
            {
                Text = "替代材料: " + string.Join(" / ", altNames),
                FontSize = 10.5,
                Foreground = TextMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
        }

        if (limit.HasValue || !string.IsNullOrEmpty(meta.PurchaseLimitText) || amount.HasValue)
        {
            anyShown = true;
            var limRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            if (limit.HasValue)
                limRow.Children.Add(MakeChip($"限购引用: {limit.Value}", TextBadgeBlue));
            else if (!string.IsNullOrEmpty(meta.PurchaseLimitText))
                limRow.Children.Add(MakeChip(meta.PurchaseLimitText, TextBadgeBlue));
            if (amount.HasValue)
                limRow.Children.Add(MakeChip($"单次购买: {amount.Value}", TextBadgeBlue));
            _effectiveCostContent.Children.Add(limRow);
        }

        if (!anyShown)
        {
            _effectiveCostContent.Children.Add(new TextBlock
            {
                Text = "免费 / 未配置购买材料与金币价格",
                FontSize = 11,
                Foreground = TextDim
            });
        }
    }

    private void RefreshRightInspector()
    {
        if (_selectedItem == null || _group == null)
        {
            _selIcon.Source = null;
            _selIconFrame.BorderBrush = BorderCardIdle;
            _selName.Text = "未选中商品";
            _selName.Foreground = Brushes.Black;
            _selSub.Text = string.Empty;
            _quickSourceCaption.Text = string.Empty;
            _qCode.Text = string.Empty;
            _qPrice.Text = string.Empty;
            _qAmount.Text = string.Empty;
            _qLimit.Text = string.Empty;
            _qMat1Code.Text = string.Empty;
            _qMat1Cnt.Text = string.Empty;
            _qMat2Code.Text = string.Empty;
            _qMat2Cnt.Text = string.Empty;
            RenderEffectiveCostBox(null, null);
            _fields.ItemsSource = null;
            return;
        }

        int code = _selectedItem.ItemCode ?? -1;
        var meta = Shop100Bridge.GetItemVisualMeta(_group, code);
        var rc = Shop100Bridge.GetRarityColor(meta.Rarity);
        _selIcon.Source = meta.Icon;
        _selIconFrame.BorderBrush = new SolidColorBrush(rc);
        _selName.Text = code < 0 ? "空位 (-1)" : meta.Name;
        _selName.Foreground = code < 0 ? Brushes.Gray : new SolidColorBrush(DarkenForLightBg(rc));
        _selSub.Text = _selectedItem.SlotToken != null
            ? $"代码: {code}  ·  条目编号: {_selectedItem.Slot}"
            : $"代码: {code}  ·  位置: #{(_selectedItem.Slot ?? 0) + 1}";

        RenderEffectiveCostBox(_selectedItem, meta);

        // Pre-populate quick editor with effective values (.shp override if set, else .stk/.equ defaults)
        var shpPrice = _selectedItem.GetIntField("[price]");
        var shpMats = _selectedItem.GetNeedMaterials();
        bool hasShpPrice = shpPrice.HasValue;
        bool hasShpMats = shpMats.Count > 0;
        var effPrice = shpPrice ?? meta.DefaultPrice;
        var effMats = hasShpMats ? shpMats : meta.DefaultMaterials;

        _quickSourceCaption.Text = (hasShpPrice || hasShpMats)
            ? $"当前显示: {(hasShpPrice ? "价格=商店覆写" : "价格=物品默认")} · {(hasShpMats ? "材料=商店覆写" : "材料=物品默认")}"
            : "当前显示: 物品文件默认值（可覆写至商店或直接写入物品文件）";

        _qCode.Text = code.ToString(CultureInfo.InvariantCulture);
        _qPrice.Text = effPrice?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _qAmount.Text = _selectedItem.GetIntField("[purchase amount]")?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _qLimit.Text = _selectedItem.GetIntField("[replace purchase limit]")?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        _qMat1Code.Text = effMats.Count >= 1 ? effMats[0].ItemCode.ToString(CultureInfo.InvariantCulture) : string.Empty;
        _qMat1Cnt.Text = effMats.Count >= 1 ? effMats[0].Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
        _qMat2Code.Text = effMats.Count >= 2 ? effMats[1].ItemCode.ToString(CultureInfo.InvariantCulture) : string.Empty;
        _qMat2Cnt.Text = effMats.Count >= 2 ? effMats[1].Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
        UpdateMaterialPreview(_qMat1Code, _qMat1Name);
        UpdateMaterialPreview(_qMat2Code, _qMat2Name);

        _fields.ItemsSource = _selectedItem.Fields.Select(f => new FieldRow(f, _group)).ToArray();
        if (_fields.Items.Count > 0)
            _fields.SelectedIndex = 0;
    }

    private static Color DarkenForLightBg(Color c)
    {
        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        if (lum <= 0.6) return c;
        double f = 0.55;
        return Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
    }

    private void UpdateMaterialPreview(TextBox codeBox, TextBlock target)
    {
        if (_group == null || !int.TryParse(codeBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) || c <= 0)
        {
            target.Text = string.Empty;
            return;
        }
        target.Text = "→ " + Shop100Bridge.ResolveItemName(_group, c);
    }

    private void SelectRawField()
    {
        if (_fields.SelectedItem is FieldRow fr)
        {
            _rawValue.Text = fr.Field.Token.DisplayValue;
            byte t = fr.Field.Token.Type;
            bool editable = (t == 2 || t == 4);
            _rawValue.IsEnabled = editable;
            _btnRawEdit.IsEnabled = editable;
            _btnRawRemove.IsEnabled = _doc?.Format == ShopFormat.Modern115 &&
                                      Shop100Document.SupportedOptionalTags.Contains(fr.Field.RawTag, StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            _rawValue.Text = string.Empty;
            _rawValue.IsEnabled = false;
            _btnRawEdit.IsEnabled = false;
            _btnRawRemove.IsEnabled = false;
        }
    }

    // --- Editing Operations ---
    private void Ready()
    {
        if (_doc == null || _file == null || _group == null)
            throw new InvalidOperationException("请先打开 100+ 商店文件。");
        if (!_doc.IsValid)
            throw new InvalidOperationException(string.Join("；", _doc.Errors));
        if (!_doc.IsEditable100Plus)
            throw new InvalidOperationException("此文件不含可编辑的 100+ 商品列表。");
    }

    private int IndexOfSelectedInActiveList()
    {
        if (_selectedItem == null) return -1;
        var list = _doc?.Lists.FirstOrDefault(l => l.Ordinal == _activeListOrdinal);
        if (list == null) return -1;
        for (int i = 0; i < list.Items.Count; i++)
        {
            if (ReferenceEquals(list.Items[i].Start, _selectedItem.Start))
                return i;
        }
        return -1;
    }

    private void MoveSelectedBy(int delta)
    {
        Ready();
        int idx = IndexOfSelectedInActiveList();
        if (idx < 0) return;
        _selectedItem = _doc.MoveItem(_selectedItem, idx + delta);
        RenderCards();
        UpdateDirtyVisual();
        _status.Text = delta < 0 ? "已向前移动。" : "已向后移动。";
    }

    private void MoveSelectedToTop()
    {
        Ready();
        if (_selectedItem == null) return;
        _selectedItem = _doc.MoveItem(_selectedItem, 0);
        RenderCards();
        UpdateDirtyVisual();
        _status.Text = "已移至当前分页最前。";
    }

    private void MoveSelectedToBottom()
    {
        Ready();
        var list = _doc.Lists.FirstOrDefault(l => l.Ordinal == _activeListOrdinal);
        if (_selectedItem == null || list == null) return;
        _selectedItem = _doc.MoveItem(_selectedItem, Math.Max(0, list.Items.Count - 1));
        RenderCards();
        UpdateDirtyVisual();
        _status.Text = "已移至当前分页最后。";
    }

    private void MoveSelectedToTargetList()
    {
        Ready();
        if (_selectedItem == null || _moveTargetCombo.SelectedItem is not MoveTargetRow tr)
            return;
        _selectedItem = _doc.MoveItemToList(_selectedItem, tr.Ordinal);
        RebuildTabGroups(tr.Ordinal, -1);
        UpdateDirtyVisual();
        _status.Text = $"已移动商品至分页「{tr.Title}」。";
    }

    private int NewSlot()
    {
        var used = _doc.Items.Select(i => i.Slot ?? -1).ToHashSet();
        for (int i = 0; i < int.MaxValue; i++)
        {
            if (!used.Contains(i))
                return i;
        }
        throw new InvalidOperationException("无可用条目编号。");
    }

    private void Clone()
    {
        Ready();
        if (_selectedItem == null) return;
        _selectedItem = _doc.CloneItem(_selectedItem, NewSlot());
        RebuildTabGroups(_selectedItem.ListOrdinal, _activeTabGroupIdx);
        UpdateDirtyVisual();
        _status.Text = "已复制商品及其原有字段。";
    }

    private void Add()
    {
        Ready();
        if (_activeListOrdinal < 0) return;
        _selectedItem = _doc.AddItem(_activeListOrdinal, NewSlot(), -1, t => Shop100Bridge.TagId(_group, t));
        RebuildTabGroups(_activeListOrdinal, _activeTabGroupIdx);
        UpdateDirtyVisual();
        _status.Text = "已新增空位 (-1)，可在右侧修改商品代码或直接拖拽物品。";
    }

    private void Delete()
    {
        Ready();
        if (_selectedItem == null) return;
        var meta = Shop100Bridge.GetItemVisualMeta(_group, _selectedItem.ItemCode ?? -1);
        if (MessageBox.Show(_owner, $"删除商品「{meta.Name}」（代码 {_selectedItem.ItemCode}）？", "删除商品", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            int ord = _selectedItem.ListOrdinal;
            _doc.DeleteItem(_selectedItem);
            _selectedItem = null;
            RebuildTabGroups(ord, _activeTabGroupIdx);
            UpdateDirtyVisual();
            _status.Text = "商品已移除（尚未应用）。";
        }
    }

    private void ApplyQuickCode()
    {
        Ready();
        if (_selectedItem?.CodeToken == null) return;
        _doc.SetValue(_selectedItem.CodeToken, _qCode.Text.Trim());
        RenderCards();
        UpdateDirtyVisual();
        _status.Text = "商品代码已修改，点击「应用修改」写回。";
    }

    private void ApplyQuickSingleTag(string tag, string text)
    {
        Ready();
        if (_selectedItem == null) return;
        text = (text ?? string.Empty).Trim();
        int[] values = string.IsNullOrEmpty(text)
            ? Array.Empty<int>()
            : new[] { int.Parse(text, CultureInfo.InvariantCulture) };
        _selectedItem = _doc.SetOrAddIntegerField(_selectedItem, tag, values, t => Shop100Bridge.TagId(_group, t));
        RenderCards();
        UpdateDirtyVisual();
        _status.Text = values.Length == 0 ? $"已清除 {tag}。" : $"已更新 {tag} = {values[0]}。";
    }

    private void ApplyQuickMaterials()
    {
        Ready();
        if (_selectedItem == null) return;
        var vals = new List<int>(4);
        string c1 = _qMat1Code.Text.Trim(), n1 = _qMat1Cnt.Text.Trim();
        string c2 = _qMat2Code.Text.Trim(), n2 = _qMat2Cnt.Text.Trim();
        if (!string.IsNullOrEmpty(c1) || !string.IsNullOrEmpty(n1))
        {
            vals.Add(int.Parse(c1, CultureInfo.InvariantCulture));
            vals.Add(int.Parse(n1, CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrEmpty(c2) || !string.IsNullOrEmpty(n2))
        {
            vals.Add(int.Parse(c2, CultureInfo.InvariantCulture));
            vals.Add(int.Parse(n2, CultureInfo.InvariantCulture));
        }
        _selectedItem = _doc.SetOrAddIntegerField(_selectedItem, "[need material]", vals, t => Shop100Bridge.TagId(_group, t));
        RenderCards();
        UpdateDirtyVisual();
        _status.Text = vals.Count == 0 ? "已清除所需材料。" : $"已更新所需材料（{vals.Count / 2} 种）。";
    }

    private void ClearQuickMaterials()
    {
        Ready();
        if (_selectedItem == null) return;
        _selectedItem = _doc.SetOrAddIntegerField(_selectedItem, "[need material]", Array.Empty<int>(), t => Shop100Bridge.TagId(_group, t));
        RenderCards();
        UpdateDirtyVisual();
        _status.Text = "已清除商店 (.shp) 材料覆写，恢复物品文件默认值。";
    }

    private void ApplyQuickToItemFile()
    {
        Ready();
        if (_selectedItem == null || _group == null) return;
        int code = _selectedItem.ItemCode ?? -1;
        if (code < 0)
            throw new InvalidOperationException("请先为该空位设置有效商品代码。");

        string pText = _qPrice.Text.Trim();
        int? newPrice = string.IsNullOrEmpty(pText) ? null : int.Parse(pText, CultureInfo.InvariantCulture);

        var mats = new List<(int Code, int Count)>(2);
        string c1 = _qMat1Code.Text.Trim(), n1 = _qMat1Cnt.Text.Trim();
        string c2 = _qMat2Code.Text.Trim(), n2 = _qMat2Cnt.Text.Trim();
        if (!string.IsNullOrEmpty(c1) || !string.IsNullOrEmpty(n1))
            mats.Add((int.Parse(c1, CultureInfo.InvariantCulture), int.Parse(n1, CultureInfo.InvariantCulture)));
        if (!string.IsNullOrEmpty(c2) || !string.IsNullOrEmpty(n2))
            mats.Add((int.Parse(c2, CultureInfo.InvariantCulture), int.Parse(n2, CultureInfo.InvariantCulture)));

        bool changed = Shop100Bridge.UpdateItemFileCost(_group, code, newPrice, mats, updatePrice: true, updateMaterials: true);
        RenderCards();
        _status.Text = changed
            ? $"已直接写入物品文件（ID {code}）的价格与材料，请在主窗口保存 PVF。"
            : $"物品文件（ID {code}）的价格与材料未发生变化。";
    }

    private void EditRawField()
    {
        Ready();
        if (_fields.SelectedItem is FieldRow fr && _selectedItem != null)
        {
            _doc.SetValue(fr.Field.Token, _rawValue.Text.Trim());
            var chosen = fr.Field.Token;
            RenderCards();
            _fields.SelectedItem = _fields.Items.Cast<FieldRow>().FirstOrDefault(f => ReferenceEquals(f.Field.Token, chosen));
            UpdateDirtyVisual();
            _status.Text = "字段已修改，点击「应用修改」写回。";
        }
    }

    private void RemoveSelectedField()
    {
        Ready();
        if (_fields.SelectedItem is FieldRow fr && _selectedItem != null)
        {
            string tag = fr.Field.RawTag;
            _selectedItem = _doc.RemoveOptionalField(_selectedItem, tag);
            RenderCards();
            UpdateDirtyVisual();
            _status.Text = $"已移除字段 {tag}。";
        }
    }

    private void AddField()
    {
        Ready();
        if (_selectedItem != null && _optionalField.SelectedItem is string tag)
        {
            int[] values = _optionalValue.Text
                .Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .Select(v => int.Parse(v, CultureInfo.InvariantCulture))
                .ToArray();
            _selectedItem = _doc.AddIntegerField(_selectedItem, tag, values, t => Shop100Bridge.TagId(_group, t));
            RenderCards();
            UpdateDirtyVisual();
            _status.Text = $"已添加字段 {tag}。";
        }
    }

    public bool CanLeave()
    {
        if (!Dirty)
            return true;

        var res = MessageBox.Show(
            _owner,
            "当前商店有尚未应用的修改。应用后继续吗？\n选择“否”将放弃本面板的修改。",
            "NPC商店设计器",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Cancel) return false;
        if (res == MessageBoxResult.No) return true;

        try
        {
            Apply();
            return !Dirty;
        }
        catch (Exception ex)
        {
            _status.Text = ex.GetBaseException().Message;
            return false;
        }
    }

    private void Apply()
    {
        Ready();
        byte[] edited = _doc.ToBytes();
        var currentPvf = AppCore.ViewModelBase?.PVF;
        if (!ReferenceEquals(_group, currentPvf))
            throw new InvalidOperationException("当前 PVF 已切换，请重新打开商店。");
        if (!_group.FileList.TryGetValue(_file.FileName, out var liveFile) || !ReferenceEquals(_file, liveFile))
            throw new InvalidOperationException("商店文件已被替换，请重新载入。");

        object textEditor = Shop100Bridge.TextEditorForFile(_file);
        if (textEditor != null)
        {
            var prop = textEditor.GetType().GetProperty("TextIsChanged");
            if (prop?.GetValue(textEditor) is bool changed && changed)
                throw new InvalidOperationException("主窗口中该商店的文本尚有未应用修改，请先保存文本或撤销文本修改。");
        }

        if (!Shop100Bridge.ParseDocument(edited, _group).IsValid)
            throw new InvalidOperationException("修改后的结构校验失败。");

        bool applied = Shop100Bridge.ApplyBytes(_file, _baseline, edited);
        if (applied)
            textEditor?.GetType().GetMethod("RefDocumentText")?.Invoke(textEditor, null);

        _baseline = edited;
        UpdateDirtyVisual();
        _status.Text = applied
            ? "修改已应用到当前 PVF，请通过主窗口保存 PVF 文件。"
            : "没有需要应用的修改。";
    }
}
