using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PvfUtility.SpeedOpt;

public enum ShopFormat
{
    Legacy = 0,
    Modern115 = 1,
    V100ItemList = 2,
    V100EmptySellInfo = 3
}

public sealed class ShopToken
{
    public byte Type { get; }
    public int Value { get; internal set; }
    public int OriginalOffset { get; }
    public string Text { get; internal set; }

    public string DisplayValue
    {
        get
        {
            if (Type == 4)
                return BitConverter.Int32BitsToSingle(Value).ToString("R", CultureInfo.InvariantCulture);
            if (Type == 5 || Type == 7 || Type == 8)
                return Text ?? string.Empty;
            return Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    internal ShopToken(byte type, int value, int offset, string text)
    {
        Type = type;
        Value = value;
        OriginalOffset = offset;
        Text = text ?? string.Empty;
    }

    internal ShopToken Copy() => new ShopToken(Type, Value, -1, Text);
}

public sealed class ShopField
{
    public string Path { get; }
    public ShopToken Token { get; }
    public string RawTag { get; }
    public int IndexInTag { get; }

    internal ShopField(string path, ShopToken token, string rawTag = "", int indexInTag = 0)
    {
        Path = path;
        Token = token;
        RawTag = rawTag;
        IndexInTag = indexInTag;
    }
}

public sealed class ShopItem
{
    internal ShopToken Start;
    internal ShopToken End;

    public int ListOrdinal { get; internal set; }
    public ShopFormat ItemFormat { get; internal set; }
    public string TabName { get; internal set; } = string.Empty;
    public ShopToken SlotToken { get; internal set; }
    public ShopToken CodeToken { get; internal set; }
    public int VirtualSlot { get; internal set; }
    public int? Slot => SlotToken != null ? SlotToken.Value : (ItemFormat == ShopFormat.V100ItemList ? VirtualSlot : (int?)null);
    public int? ItemCode => CodeToken?.Value;
    public IReadOnlyList<ShopField> Fields { get; internal set; } = Array.Empty<ShopField>();

    public int? GetIntField(string tag)
    {
        if (string.IsNullOrEmpty(tag) || Fields == null)
            return null;
        for (int i = 0; i < Fields.Count; i++)
        {
            var f = Fields[i];
            if (f.Token.Type == 2 && string.Equals(f.RawTag, tag, StringComparison.OrdinalIgnoreCase))
                return f.Token.Value;
        }
        return null;
    }

    public List<(int ItemCode, int Count)> GetNeedMaterials()
    {
        var result = new List<(int, int)>();
        if (Fields == null)
            return result;
        int? pendingCode = null;
        for (int i = 0; i < Fields.Count; i++)
        {
            var f = Fields[i];
            if (f.Token.Type != 2 || !string.Equals(f.RawTag, "[need material]", StringComparison.OrdinalIgnoreCase))
                continue;
            if ((f.IndexInTag & 1) == 0)
            {
                pendingCode = f.Token.Value;
            }
            else if (pendingCode.HasValue)
            {
                result.Add((pendingCode.Value, f.Token.Value));
                pendingCode = null;
            }
        }
        return result;
    }
}

public sealed class ShopList
{
    internal ShopToken Start;
    internal ShopToken End;

    public int Ordinal { get; internal set; }
    public ShopFormat ListFormat { get; internal set; }
    public string TabName { get; internal set; } = string.Empty;
    public string CategoryName { get; internal set; } = string.Empty;
    public IReadOnlyList<ShopItem> Items { get; internal set; } = Array.Empty<ShopItem>();
}

/// <summary>
/// Unified lossless binary token parser and editor for all DNF 100+ .shp formats:
/// - Modern115: [sell item list] -> [item] slot [index] code [optional fields...] [/item]
/// - V100ItemList: [sell info] -> optional [tab]/[category entry] -> [item list] code1 code2 ... [/item list]
/// - V100EmptySellInfo: [sell info] with no list block
/// - Legacy: [sell item] (routed to traditional editor)
/// </summary>
public sealed class Shop100Document
{
    public static readonly string[] SupportedOptionalTags =
    {
        "[price]",
        "[purchase amount]",
        "[need material]",
        "[replace purchase limit]",
        "[replace refund purchase item]"
    };

    private static readonly HashSet<string> PositiveIntTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "[purchase amount]",
        "[need material]",
        "[replace purchase limit]",
        "[replace refund purchase item]"
    };

    private readonly byte[] _header;
    private readonly byte[] _sourceBytes;
    private readonly byte[] _tail;
    private readonly Func<int, string> _resolve;
    private readonly List<ShopToken> _tokens;
    private readonly List<string> _initialErrors;

    public IReadOnlyList<ShopToken> Tokens => _tokens.AsReadOnly();
    public byte[] SourceBytes => (byte[])_sourceBytes.Clone();
    public ShopFormat Format { get; private set; } = ShopFormat.Legacy;
    public IReadOnlyList<ShopList> Lists { get; private set; } = Array.Empty<ShopList>();
    public IReadOnlyList<ShopItem> Items { get; private set; } = Array.Empty<ShopItem>();
    public IReadOnlyList<string> Errors { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    public bool IsValid => Errors.Count == 0;
    public bool IsModern => Format == ShopFormat.Modern115;
    public bool IsModern100Plus => Format == ShopFormat.Modern115 || Format == ShopFormat.V100ItemList || Format == ShopFormat.V100EmptySellInfo;
    public bool IsEditable100Plus => (Format == ShopFormat.Modern115 || Format == ShopFormat.V100ItemList) && Lists.Count > 0;

    private Shop100Document(byte[] source, Func<int, string> resolver)
    {
        _sourceBytes = (byte[])source.Clone();
        _resolve = resolver;
        _tokens = new List<ShopToken>(Math.Max(16, source.Length / 5));
        _initialErrors = new List<string>();

        int headerLen = (source.Length >= 2 && source[0] == 0xB0 && source[1] == 0xD0) ? 2 : 0;
        _header = headerLen > 0 ? source.Take(headerLen).ToArray() : Array.Empty<byte>();
        if (headerLen == 0)
            _initialErrors.Add("缺少 PVF 二进制脚本头 B0 D0。");

        int tailLen = (source.Length - headerLen) % 5;
        _tail = tailLen > 0 ? source.Skip(source.Length - tailLen).ToArray() : Array.Empty<byte>();
        if (tailLen > 3 || _tail.Any(b => b != 0))
            _initialErrors.Add("PVF 数据尾部不是完整令牌或 0 到 3 字节零填充。");

        int limit = source.Length - tailLen;
        for (int offset = headerLen; offset + 4 < limit; offset += 5)
        {
            byte t = source[offset];
            int v = BitConverter.ToInt32(source, offset + 1);
            string text = string.Empty;
            if (t == 5 || t == 7 || t == 8)
            {
                try
                {
                    text = _resolve(v) ?? string.Empty;
                }
                catch (Exception ex)
                {
                    if (t == 5)
                        _initialErrors.Add($"标签无法解析，偏移 {offset}：{ex.Message}");
                }

                if (t == 5 && !(text.Length >= 2 && text[0] == '[' && text[^1] == ']'))
                    _initialErrors.Add($"无效标签，偏移 {offset}。");
            }
            _tokens.Add(new ShopToken(t, v, offset, text));
        }

        Reparse();
    }

    public static Shop100Document Parse(byte[] source, Func<int, string> resolve)
        => new Shop100Document(source ?? throw new ArgumentNullException(nameof(source)), resolve ?? throw new ArgumentNullException(nameof(resolve)));

    private static string TagOf(ShopToken t)
        => t.Type == 5 ? t.Text.Trim().ToLowerInvariant() : string.Empty;

    private string ReadLabel(int index, string fallback)
    {
        if (index < _tokens.Count)
        {
            var tok = _tokens[index];
            if (tok.Type == 7 || tok.Type == 8)
                return string.IsNullOrEmpty(tok.Text) ? fallback : tok.Text;
            if (tok.Type == 9)
                return $"{fallback}（本地化引用 {tok.Value}）";
        }
        return fallback;
    }

    private void Reparse()
    {
        var errors = new List<string>(_initialErrors);
        var warnings = new List<string>();

        bool hasSellItemList = false;
        bool hasSellInfo = false;
        bool hasItemList = false;
        bool hasSellItem = false;

        for (int i = 0; i < _tokens.Count; i++)
        {
            string tag = TagOf(_tokens[i]);
            if (tag.Length == 0) continue;
            if (tag == "[sell item list]") hasSellItemList = true;
            else if (tag == "[sell info]") hasSellInfo = true;
            else if (tag == "[item list]") hasItemList = true;
            else if (tag == "[sell item]") hasSellItem = true;
        }

        if (hasSellItemList)
        {
            Format = ShopFormat.Modern115;
            ParseModern115(errors, warnings);
        }
        else if (hasItemList && !hasSellItem)
        {
            Format = ShopFormat.V100ItemList;
            ParseV100ItemList(errors, warnings);
        }
        else if (hasSellInfo && !hasSellItem)
        {
            Format = ShopFormat.V100EmptySellInfo;
            Lists = Array.Empty<ShopList>();
            Items = Array.Empty<ShopItem>();
        }
        else
        {
            Format = ShopFormat.Legacy;
            Lists = Array.Empty<ShopList>();
            Items = Array.Empty<ShopItem>();
        }

        Errors = errors;
        Warnings = warnings;
    }

    private void ParseModern115(List<string> errors, List<string> warnings)
    {
        var lists = new List<ShopList>();
        var allItems = new List<ShopItem>();
        ShopList currentList = null;
        List<ShopItem> currentListItems = null;
        ShopItem currentItem = null;
        int itemStart = -1;
        string tabName = "默认商品页";
        string categoryName = string.Empty;

        for (int i = 0; i < _tokens.Count; i++)
        {
            string tag = TagOf(_tokens[i]);
            if (tag.Length == 0) continue;

            if (tag == "[tab]" && currentList == null)
            {
                tabName = ReadLabel(i + 1, "商品页");
                categoryName = string.Empty;
                continue;
            }
            if (tag == "[/tab]" && currentList == null)
            {
                if (tabName == "默认商品页")
                    warnings.Add($"忽略多余的 [/tab] 标签（偏移 {_tokens[i].OriginalOffset}）。");
                tabName = "默认商品页";
                categoryName = string.Empty;
                continue;
            }
            if (tag == "[category entry]" && currentList == null)
            {
                categoryName = ReadCategoryName(i, "[sell item list]");
                continue;
            }
            if (tag == "[/category entry]" && currentList == null)
            {
                if (string.IsNullOrEmpty(categoryName))
                    warnings.Add($"忽略多余的 [/category entry] 标签（偏移 {_tokens[i].OriginalOffset}）。");
                categoryName = string.Empty;
                continue;
            }

            switch (tag)
            {
                case "[sell item list]":
                    if (currentList != null)
                    {
                        errors.Add($"商品列表嵌套，偏移 {_tokens[i].OriginalOffset}。");
                    }
                    else
                    {
                        currentList = new ShopList
                        {
                            Ordinal = lists.Count,
                            ListFormat = ShopFormat.Modern115,
                            TabName = tabName,
                            CategoryName = categoryName,
                            Start = _tokens[i]
                        };
                        currentListItems = new List<ShopItem>();
                        lists.Add(currentList);
                    }
                    break;

                case "[/sell item list]":
                    if (currentList == null)
                    {
                        // Official Nexon data (e.g. 115CN itemshop/100000607_odruz.shp) contains stray orphan [/sell item list].
                        // Preserve the token untouched in _tokens so ToBytes() remains byte-exact!
                        warnings.Add($"已容错保留多余的 [/sell item list] 标签（偏移 {_tokens[i].OriginalOffset}）。");
                        continue;
                    }
                    if (currentItem != null)
                    {
                        errors.Add($"列表 {currentList.Ordinal} 有未闭合商品。");
                        currentItem = null;
                    }
                    currentList.End = _tokens[i];
                    currentList.Items = currentListItems;
                    currentList = null;
                    currentListItems = null;
                    break;

                case "[item]":
                    if (currentList != null)
                    {
                        if (currentItem != null)
                        {
                            errors.Add($"列表 {currentList.Ordinal} 商品块嵌套。");
                        }
                        else
                        {
                            currentItem = new ShopItem
                            {
                                ListOrdinal = currentList.Ordinal,
                                ItemFormat = ShopFormat.Modern115,
                                TabName = currentList.TabName,
                                Start = _tokens[i]
                            };
                            itemStart = i;
                        }
                    }
                    break;

                case "[/item]":
                    if (currentList != null)
                    {
                        if (currentItem == null)
                        {
                            errors.Add($"列表 {currentList.Ordinal} 商品结束标签没有起始标签。");
                        }
                        else
                        {
                            currentItem.End = _tokens[i];
                            ParseModern115Item(currentItem, itemStart, i, errors);
                            currentListItems.Add(currentItem);
                            allItems.Add(currentItem);
                            currentItem = null;
                        }
                    }
                    break;
            }
        }

        if (currentList != null)
        {
            errors.Add($"列表 {currentList.Ordinal} 未闭合。");
            currentList.Items = currentListItems;
        }

        Lists = lists;
        Items = allItems;
    }

    private void ParseV100ItemList(List<string> errors, List<string> warnings)
    {
        var lists = new List<ShopList>();
        var allItems = new List<ShopItem>();
        ShopList currentList = null;
        List<ShopItem> currentListItems = null;
        string tabName = "默认商品页";
        string categoryName = string.Empty;

        for (int i = 0; i < _tokens.Count; i++)
        {
            var tok = _tokens[i];
            string tag = TagOf(tok);

            if (tag.Length > 0)
            {
                if (tag == "[tab]" && currentList == null)
                {
                    tabName = ReadLabel(i + 1, "商品页");
                    categoryName = string.Empty;
                    continue;
                }
                if (tag == "[/tab]")
                {
                    if (currentList != null)
                    {
                        warnings.Add($"已容错闭合未显式结束的 [item list] {currentList.Ordinal}（位于 [/tab] 偏移 {tok.OriginalOffset} 前）。");
                        currentList.End = tok;
                        currentList.Items = currentListItems;
                        currentList = null;
                        currentListItems = null;
                    }
                    else if (tabName == "默认商品页")
                    {
                        warnings.Add($"忽略多余的 [/tab] 标签（偏移 {tok.OriginalOffset}）。");
                    }
                    tabName = "默认商品页";
                    categoryName = string.Empty;
                    continue;
                }
                if (tag == "[category entry]")
                {
                    if (currentList != null)
                    {
                        warnings.Add($"已容错闭合未显式结束的 [item list] {currentList.Ordinal}（位于 [category entry] 偏移 {tok.OriginalOffset} 前）。");
                        currentList.End = tok;
                        currentList.Items = currentListItems;
                        currentList = null;
                        currentListItems = null;
                    }
                    categoryName = ReadCategoryName(i, "[item list]");
                    continue;
                }
                if (tag == "[/category entry]")
                {
                    if (currentList != null)
                    {
                        warnings.Add($"已容错闭合未显式结束的 [item list] {currentList.Ordinal}（位于 [/category entry] 偏移 {tok.OriginalOffset} 前）。");
                        currentList.End = tok;
                        currentList.Items = currentListItems;
                        currentList = null;
                        currentListItems = null;
                    }
                    else if (string.IsNullOrEmpty(categoryName))
                    {
                        warnings.Add($"忽略多余的 [/category entry] 标签（偏移 {tok.OriginalOffset}）。");
                    }
                    categoryName = string.Empty;
                    continue;
                }
                if (tag == "[item list]")
                {
                    if (currentList != null)
                    {
                        // Official Nexon files (e.g. 100US equipmentshop24.shp) occasionally omit [/item list]
                        // or write [item list] twice. Close previous list at this boundary and keep all tokens intact!
                        warnings.Add($"已容错闭合未显式结束的 [item list] {currentList.Ordinal}（位于下一 [item list] 偏移 {tok.OriginalOffset} 前）。");
                        currentList.End = tok;
                        currentList.Items = currentListItems;
                        currentList = null;
                        currentListItems = null;
                    }
                    currentList = new ShopList
                    {
                        Ordinal = lists.Count,
                        ListFormat = ShopFormat.V100ItemList,
                        TabName = tabName,
                        CategoryName = categoryName,
                        Start = tok
                    };
                    currentListItems = new List<ShopItem>();
                    lists.Add(currentList);
                    continue;
                }
                if (tag == "[/item list]")
                {
                    if (currentList == null)
                    {
                        warnings.Add($"已容错保留多余的 [/item list] 标签（偏移 {tok.OriginalOffset}）。");
                        continue;
                    }
                    currentList.End = tok;
                    currentList.Items = currentListItems;
                    currentList = null;
                    currentListItems = null;
                    continue;
                }
            }
            else if (currentList != null && tok.Type == 2)
            {
                var item = new ShopItem
                {
                    ListOrdinal = currentList.Ordinal,
                    ItemFormat = ShopFormat.V100ItemList,
                    TabName = currentList.TabName,
                    Start = tok,
                    End = tok,
                    CodeToken = tok,
                    VirtualSlot = currentListItems.Count,
                    Fields = new[] { new ShopField("[item list] #0", tok, "[item list]", 0) }
                };
                currentListItems.Add(item);
                allItems.Add(item);
            }
            else if (currentList != null)
            {
                warnings.Add($"列表 {currentList.Ordinal} 内包含非整数令牌（类型 {tok.Type}，偏移 {tok.OriginalOffset}），已原样保留。");
            }
        }

        if (currentList != null)
        {
            errors.Add($"[item list] {currentList.Ordinal} 未闭合。");
            currentList.Items = currentListItems;
        }

        Lists = lists;
        Items = allItems;
    }

    private string ReadCategoryName(int startIdx, string listTag)
    {
        string categoryName = ReadLabel(startIdx + 1, "分类");
        for (int j = startIdx + 1; j < _tokens.Count; j++)
        {
            string t = TagOf(_tokens[j]);
            if (t == listTag || t == "[/category entry]" || t == "[category entry]")
                break;
            if (t == "[id]" && j + 1 < _tokens.Count && _tokens[j + 1].Type == 2)
                return "分类 " + _tokens[j + 1].Value.ToString(CultureInfo.InvariantCulture);
        }
        return categoryName;
    }

    private void ParseModern115Item(ShopItem item, int start, int end, List<string> errors)
    {
        var fields = new List<ShopField>();
        string currentTag = "[item]";
        var stack = new List<string>();
        int idxInTag = 0;
        int indexTagCount = 0;

        var pairedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int k = start + 1; k < end; k++)
        {
            string kt = TagOf(_tokens[k]);
            if (kt.StartsWith("[/", StringComparison.Ordinal))
                pairedTags.Add("[" + kt.Substring(2));
        }

        if (start + 1 < end && _tokens[start + 1].Type == 2)
            item.SlotToken = _tokens[start + 1];
        else
            errors.Add($"列表 {item.ListOrdinal} 的商品缺少整数条目编号。");

        for (int k = start + 1; k < end; k++)
        {
            var tok = _tokens[k];
            string tag = TagOf(tok);
            if (tok.Type == 5)
            {
                if (tag.StartsWith("[/", StringComparison.Ordinal))
                {
                    string opener = "[" + tag.Substring(2);
                    int last = stack.LastIndexOf(opener);
                    if (last >= 0)
                        stack.RemoveRange(last, stack.Count - last);
                    currentTag = stack.Count > 0 ? stack[^1] : "[item]";
                    idxInTag = 0;
                    continue;
                }
                currentTag = tag;
                idxInTag = 0;
                if (pairedTags.Contains(tag))
                    stack.Add(tag);

                if (tag == "[index]" && stack.Count == 0)
                {
                    indexTagCount++;
                    if (k + 1 < end && _tokens[k + 1].Type == 2 && (k + 2 == end || _tokens[k + 2].Type == 5))
                        item.CodeToken = _tokens[k + 1];
                }
            }
            else
            {
                string path = stack.Count == 0
                    ? currentTag
                    : string.Join("/", stack) + (stack[^1] == currentTag ? string.Empty : "/" + currentTag);
                fields.Add(new ShopField(path + " #" + idxInTag, tok, currentTag, idxInTag));
                idxInTag++;
            }
        }

        if (indexTagCount != 1 || item.CodeToken == null)
            errors.Add($"列表 {item.ListOrdinal} 条目 {item.Slot} 必须有唯一的整数 [index]。");

        item.Fields = fields;
    }

    private void RequireValid()
    {
        if (!IsValid)
            throw new InvalidOperationException(string.Join("\n", Errors));
    }

    private void RequireToken(ShopToken token)
    {
        RequireValid();
        if (!_tokens.Contains(token))
            throw new InvalidOperationException("字段已失效，请刷新商品。");
    }

    private ShopItem RequireItem(ShopItem item)
    {
        RequireValid();
        return Items.FirstOrDefault(x => ReferenceEquals(x.Start, item.Start))
               ?? throw new InvalidOperationException("商品已失效，请刷新列表。");
    }

    private void CheckNewSlot(int slot, ShopItem except = null)
    {
        if (Format != ShopFormat.Modern115)
            return;
        if (slot < 0)
            throw new ArgumentOutOfRangeException(nameof(slot), "条目编号不能为负数。");
        if (Items.Any(i => !ReferenceEquals(i.Start, except?.Start) && i.Slot == slot))
            throw new ArgumentException("该条目编号已被其他商品使用。", nameof(slot));
    }

    private ShopToken MakeTagToken(string tag, Func<string, int> tagId)
    {
        int id = tagId(tag);
        if (id < 0)
            throw new InvalidOperationException("字符串表缺少标签 " + tag);
        string text = _resolve(id);
        if (!string.Equals(text, tag, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("标签ID解析不匹配：" + tag);
        return new ShopToken(5, id, -1, text);
    }

    public void SetInteger(ShopToken token, int value)
    {
        RequireToken(token);
        if (token.Type != 2)
            throw new ArgumentException("该字段不是整数。");
        if (value == token.Value)
            return;

        if (Format == ShopFormat.Modern115)
        {
            var slotOwner = Items.FirstOrDefault(i => ReferenceEquals(i.SlotToken, token));
            if (slotOwner != null)
                CheckNewSlot(value, slotOwner);

            if (Items.Any(i => ReferenceEquals(i.CodeToken, token)) && value < -1)
                throw new ArgumentOutOfRangeException(nameof(value), "商品代码不能小于 -1；-1 表示原有空位。");

            var field = Items.SelectMany(i => i.Fields).FirstOrDefault(f => ReferenceEquals(f.Token, token));
            if (field != null)
            {
                string tag = field.RawTag;
                if (string.Equals(tag, "[price]", StringComparison.OrdinalIgnoreCase) && value < 0)
                    throw new ArgumentOutOfRangeException(nameof(value), "价格不能为负数。");
                if (PositiveIntTags.Contains(tag) && value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(value), "数量、材料代码与引用代码必须为正整数。");
            }
        }
        else if (Format == ShopFormat.V100ItemList)
        {
            if (value < -1)
                throw new ArgumentOutOfRangeException(nameof(value), "商品代码不能小于 -1；-1 表示空位。");
        }

        token.Value = value;
    }

    public void SetFloat(ShopToken token, float value)
    {
        RequireToken(token);
        if (token.Type != 4)
            throw new ArgumentException("该字段不是浮点数。");
        if (float.IsNaN(value) || float.IsInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value), "浮点值必须有限。");
        token.Value = BitConverter.SingleToInt32Bits(value);
    }

    public void SetValue(ShopToken token, string value)
    {
        if (token.Type == 2)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                throw new FormatException("请输入 32 位整数。");
            SetInteger(token, v);
            return;
        }
        if (token.Type == 4)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float fv))
                throw new FormatException("请输入有效浮点数。");
            SetFloat(token, fv);
            return;
        }
        throw new InvalidOperationException("字符串、链接与未知类型只读，原始数据将保留。");
    }

    public ShopItem AddItem(int listOrdinal, int slot, int itemCode, Func<string, int> tagId)
    {
        RequireValid();
        if (itemCode < -1)
            throw new ArgumentOutOfRangeException(nameof(itemCode), "商品代码不能小于 -1。");

        var list = Lists.Single(l => l.Ordinal == listOrdinal);
        int insertAt = _tokens.IndexOf(list.End);
        if (insertAt < 0)
            throw new InvalidOperationException("无法定位商品列表结束标签。");

        if (Format == ShopFormat.V100ItemList)
        {
            var added = new ShopToken(2, itemCode, -1, string.Empty);
            _tokens.Insert(insertAt, added);
            Reparse();
            RequireValid();
            return Items.Single(i => ReferenceEquals(i.CodeToken, added));
        }

        if (Format != ShopFormat.Modern115)
            throw new InvalidOperationException("当前商店格式不支持新增商品。");

        CheckNewSlot(slot);
        var addedTokens = new[]
        {
            MakeTagToken("[item]", tagId),
            new ShopToken(2, slot, -1, string.Empty),
            MakeTagToken("[index]", tagId),
            new ShopToken(2, itemCode, -1, string.Empty),
            MakeTagToken("[/item]", tagId)
        };
        _tokens.InsertRange(insertAt, addedTokens);
        Reparse();
        RequireValid();
        return Items.Single(i => ReferenceEquals(i.Start, addedTokens[0]));
    }

    public ShopItem CloneItem(ShopItem item, int newSlot)
    {
        item = RequireItem(item);

        if (Format == ShopFormat.V100ItemList)
        {
            int idx = _tokens.IndexOf(item.CodeToken);
            var copy = item.CodeToken.Copy();
            _tokens.Insert(idx + 1, copy);
            Reparse();
            RequireValid();
            return Items.Single(i => ReferenceEquals(i.CodeToken, copy));
        }

        if (Format != ShopFormat.Modern115)
            throw new InvalidOperationException("当前商店格式不支持复制商品。");

        CheckNewSlot(newSlot);
        int startIdx = _tokens.IndexOf(item.Start);
        int endIdx = _tokens.IndexOf(item.End);
        var added = _tokens.Skip(startIdx).Take(endIdx - startIdx + 1).Select(t => t.Copy()).ToArray();
        added[_tokens.IndexOf(item.SlotToken) - startIdx].Value = newSlot;
        _tokens.InsertRange(endIdx + 1, added);
        Reparse();
        RequireValid();
        return Items.Single(i => ReferenceEquals(i.Start, added[0]));
    }

    public ShopItem AddIntegerField(ShopItem item, string tag, IReadOnlyList<int> values, Func<string, int> tagId)
    {
        if (Format != ShopFormat.Modern115)
            throw new InvalidOperationException("100/110 [item list] 格式的商品仅为商品代码整数，不支持添加价格/材料等子字段。");

        item = RequireItem(item);
        if (values == null)
            throw new ArgumentNullException(nameof(values));

        tag = (tag ?? string.Empty).Trim().ToLowerInvariant();
        if (!SupportedOptionalTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("只能添加已支持的价格、购买数量、所需材料及替代引用字段。", nameof(tag));

        int startIdx = _tokens.IndexOf(item.Start);
        int endIdx = _tokens.IndexOf(item.End);
        if (_tokens.Skip(startIdx + 1).Take(endIdx - startIdx - 1).Any(t => TagOf(t) == tag))
            throw new InvalidOperationException("该商品已包含字段 " + tag + "，请编辑现有值。");

        if (tag == "[need material]")
        {
            if (values.Count != 2 && values.Count != 4)
                throw new ArgumentException("所需材料须为一组或两组“物品代码 数量”整数对。", nameof(values));
            if (values.Any(v => v <= 0))
                throw new ArgumentException("材料物品代码与数量必须为正整数。", nameof(values));
        }
        else
        {
            if (values.Count != 1)
                throw new ArgumentException("该字段必须包含一个整数。", nameof(values));
            if (tag == "[price]" ? values[0] < 0 : values[0] <= 0)
                throw new ArgumentOutOfRangeException(nameof(values), tag == "[price]" ? "价格不能为负数。" : "数量与引用代码必须为正整数。");
        }

        var list = new List<ShopToken> { MakeTagToken(tag, tagId) };
        foreach (int v in values)
            list.Add(new ShopToken(2, v, -1, string.Empty));
        if (tag == "[need material]")
            list.Add(MakeTagToken("[/need material]", tagId));

        _tokens.InsertRange(endIdx, list);
        Reparse();
        RequireValid();
        return Items.Single(i => ReferenceEquals(i.Start, item.Start));
    }

    public ShopItem RemoveOptionalField(ShopItem item, string tag)
    {
        if (Format != ShopFormat.Modern115)
            throw new InvalidOperationException("当前商店格式不支持删除子字段。");

        item = RequireItem(item);
        tag = (tag ?? string.Empty).Trim().ToLowerInvariant();
        if (!SupportedOptionalTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("只能删除可选子字段（价格、购买数量、所需材料或替代引用），不能删除 [item] 或 [index]。", nameof(tag));

        int startIdx = _tokens.IndexOf(item.Start);
        int endIdx = _tokens.IndexOf(item.End);
        int tagIdx = -1;
        for (int i = startIdx + 1; i < endIdx; i++)
        {
            if (TagOf(_tokens[i]) == tag)
            {
                tagIdx = i;
                break;
            }
        }
        if (tagIdx < 0)
            throw new InvalidOperationException("商品中未找到字段 " + tag);

        string closeTag = "[/" + tag.Substring(1);
        int removeEnd = endIdx;
        bool hasClose = false;
        for (int i = tagIdx + 1; i < endIdx; i++)
        {
            string t = TagOf(_tokens[i]);
            if (t == closeTag)
            {
                removeEnd = i + 1;
                hasClose = true;
                break;
            }
            if (!hasClose && t.Length > 0)
            {
                removeEnd = i;
                break;
            }
        }

        _tokens.RemoveRange(tagIdx, removeEnd - tagIdx);
        Reparse();
        RequireValid();
        return Items.Single(i => ReferenceEquals(i.Start, item.Start));
    }

    public void DeleteItem(ShopItem item)
    {
        item = RequireItem(item);
        int startIdx = _tokens.IndexOf(item.Start);
        int endIdx = _tokens.IndexOf(item.End);
        _tokens.RemoveRange(startIdx, endIdx - startIdx + 1);
        Reparse();
        RequireValid();
    }

    public ShopItem InsertItemAt(int listOrdinal, int insertIndex, int slot, int itemCode, Func<string, int> tagId)
    {
        RequireValid();
        if (itemCode < -1)
            throw new ArgumentOutOfRangeException(nameof(itemCode), "商品代码不能小于 -1。");

        var list = Lists.Single(l => l.Ordinal == listOrdinal);
        int clamped = Math.Clamp(insertIndex, 0, list.Items.Count);
        int insertAt = clamped < list.Items.Count
            ? _tokens.IndexOf(list.Items[clamped].Start)
            : _tokens.IndexOf(list.End);
        if (insertAt < 0)
            throw new InvalidOperationException("无法定位插入位置。");

        if (Format == ShopFormat.V100ItemList)
        {
            var added = new ShopToken(2, itemCode, -1, string.Empty);
            _tokens.Insert(insertAt, added);
            Reparse();
            RequireValid();
            return Items.Single(i => ReferenceEquals(i.CodeToken, added));
        }

        if (Format != ShopFormat.Modern115)
            throw new InvalidOperationException("当前商店格式不支持新增商品。");

        CheckNewSlot(slot);
        var addedTokens = new[]
        {
            MakeTagToken("[item]", tagId),
            new ShopToken(2, slot, -1, string.Empty),
            MakeTagToken("[index]", tagId),
            new ShopToken(2, itemCode, -1, string.Empty),
            MakeTagToken("[/item]", tagId)
        };
        _tokens.InsertRange(insertAt, addedTokens);
        Reparse();
        RequireValid();
        return Items.Single(i => ReferenceEquals(i.Start, addedTokens[0]));
    }

    public ShopItem MoveItem(ShopItem item, int targetIndexInList)
    {
        item = RequireItem(item);
        var list = Lists.Single(l => l.Ordinal == item.ListOrdinal);
        int currentIndex = -1;
        for (int i = 0; i < list.Items.Count; i++)
        {
            if (ReferenceEquals(list.Items[i].Start, item.Start))
            {
                currentIndex = i;
                break;
            }
        }
        if (currentIndex < 0)
            throw new InvalidOperationException("商品不在所属列表中。");

        int clamped = Math.Clamp(targetIndexInList, 0, list.Items.Count - 1);
        if (clamped == currentIndex)
            return item;

        int startIdx = _tokens.IndexOf(item.Start);
        int endIdx = _tokens.IndexOf(item.End);
        int count = endIdx - startIdx + 1;
        var slice = _tokens.GetRange(startIdx, count);

        // Compute anchor token BEFORE removal from the remaining items in this list
        var remaining = new List<ShopItem>(list.Items.Count - 1);
        for (int i = 0; i < list.Items.Count; i++)
        {
            if (i != currentIndex)
                remaining.Add(list.Items[i]);
        }
        ShopToken anchor = clamped < remaining.Count ? remaining[clamped].Start : list.End;

        _tokens.RemoveRange(startIdx, count);
        int destPos = _tokens.IndexOf(anchor);
        if (destPos < 0)
            throw new InvalidOperationException("无法定位移动目标位置。");
        _tokens.InsertRange(destPos, slice);

        Reparse();
        RequireValid();
        return Items.Single(i => ReferenceEquals(i.Start, slice[0]));
    }

    public ShopItem MoveItemToList(ShopItem item, int targetListOrdinal, int? targetIndexInList = null)
    {
        item = RequireItem(item);
        if (item.ListOrdinal == targetListOrdinal)
        {
            var sameList = Lists.Single(l => l.Ordinal == targetListOrdinal);
            return MoveItem(item, targetIndexInList ?? Math.Max(0, sameList.Items.Count - 1));
        }

        var targetList = Lists.Single(l => l.Ordinal == targetListOrdinal);
        int startIdx = _tokens.IndexOf(item.Start);
        int endIdx = _tokens.IndexOf(item.End);
        int count = endIdx - startIdx + 1;
        var slice = _tokens.GetRange(startIdx, count);

        ShopToken anchor;
        if (targetIndexInList.HasValue && targetIndexInList.Value >= 0 && targetIndexInList.Value < targetList.Items.Count)
            anchor = targetList.Items[targetIndexInList.Value].Start;
        else
            anchor = targetList.End;

        _tokens.RemoveRange(startIdx, count);
        int destPos = _tokens.IndexOf(anchor);
        if (destPos < 0)
            throw new InvalidOperationException("无法定位目标分页插入位置。");
        _tokens.InsertRange(destPos, slice);

        Reparse();
        RequireValid();
        return Items.Single(i => ReferenceEquals(i.Start, slice[0]));
    }

    public ShopItem SetOrAddIntegerField(ShopItem item, string tag, IReadOnlyList<int> values, Func<string, int> tagId)
    {
        if (Format != ShopFormat.Modern115)
            throw new InvalidOperationException("100/110 [item list] 格式的商品仅为商品代码整数，不支持添加价格/材料等子字段。");

        item = RequireItem(item);
        tag = (tag ?? string.Empty).Trim().ToLowerInvariant();
        if (!SupportedOptionalTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("只能编辑价格、购买数量、所需材料及替代引用字段。", nameof(tag));

        int startIdx = _tokens.IndexOf(item.Start);
        int endIdx = _tokens.IndexOf(item.End);
        bool exists = _tokens.Skip(startIdx + 1).Take(endIdx - startIdx - 1).Any(t => TagOf(t) == tag);

        if (values == null || values.Count == 0)
            return exists ? RemoveOptionalField(item, tag) : item;

        // Validate BEFORE removing existing field so invalid input never leaves the item stripped
        if (tag == "[need material]")
        {
            if (values.Count != 2 && values.Count != 4)
                throw new ArgumentException("所需材料须为一组或两组“物品代码 数量”整数对。", nameof(values));
            if (values.Any(v => v <= 0))
                throw new ArgumentException("材料物品代码与数量必须为正整数。", nameof(values));
        }
        else
        {
            if (values.Count != 1)
                throw new ArgumentException("该字段必须包含一个整数。", nameof(values));
            if (tag == "[price]" ? values[0] < 0 : values[0] <= 0)
                throw new ArgumentOutOfRangeException(nameof(values), tag == "[price]" ? "价格不能为负数。" : "数量与引用代码必须为正整数。");
        }

        if (exists)
            item = RemoveOptionalField(item, tag);

        return AddIntegerField(item, tag, values, tagId);
    }

    public byte[] ToBytes()
    {
        RequireValid();
        var result = new byte[_header.Length + _tokens.Count * 5 + _tail.Length];
        if (_header.Length > 0)
            Buffer.BlockCopy(_header, 0, result, 0, _header.Length);
        int pos = _header.Length;
        for (int i = 0; i < _tokens.Count; i++)
        {
            var tok = _tokens[i];
            result[pos] = tok.Type;
            BitConverter.GetBytes(tok.Value).CopyTo(result, pos + 1);
            pos += 5;
        }
        if (_tail.Length > 0)
            Buffer.BlockCopy(_tail, 0, result, pos, _tail.Length);
        return result;
    }
}
