using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Cn100Outer;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Services.PreviewPvfFileFolder;
using PvfCode.Services.PvfParsingNew;

namespace PvfUtility.Equipment115;

public static class StcPalette
{
	private sealed class Snapshot
	{
		public byte[]? StyleData;

		public byte[]? ColourData;

		public int StyleLen;

		public int ColourLen;

		public Dictionary<string, Brush> Colours = Empty;
	}

	private const string Styles = "etc/textstyle/textstylelist.etc";

	private const string Colours = "etc/colordatalist.etc";

	private static readonly Dictionary<string, Brush> Empty = new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConditionalWeakTable<PvfGroup, Snapshot> Cache = new ConditionalWeakTable<PvfGroup, Snapshot>();

	public static IReadOnlyDictionary<string, Brush> Get(FilePreviewDataBase? preview)
	{
		if (preview != null)
		{
			return ForGroup(preview.Pvf);
		}
		return Empty;
	}

	public static IReadOnlyDictionary<string, Brush> ForGroup(PvfGroup? group)
	{
		if (((group != null) ? ((PvfPack)group).FileList : null) == null || !((PvfPack)group).FileList.TryGetValue("etc/textstyle/textstylelist.etc", out var value) || !((PvfPack)group).FileList.TryGetValue("etc/colordatalist.etc", out var value2))
		{
			return Empty;
		}
		try
		{
			Cn100.EnsureFileData(value);
			Cn100.EnsureFileData(value2);
			Snapshot orCreateValue = Cache.GetOrCreateValue(group);
			lock (orCreateValue)
			{
				if (orCreateValue.StyleData == value.Data && orCreateValue.ColourData == value2.Data && orCreateValue.StyleLen == value.DataLen && orCreateValue.ColourLen == value2.DataLen)
				{
					return orCreateValue.Colours;
				}
				Dictionary<string, Brush> dictionary = Read(group, value, value2);
				orCreateValue.StyleData = value.Data;
				orCreateValue.ColourData = value2.Data;
				orCreateValue.StyleLen = value.DataLen;
				orCreateValue.ColourLen = value2.DataLen;
				orCreateValue.Colours = dictionary;
				return dictionary;
			}
		}
		catch
		{
			return Empty;
		}
	}

	private static List<SectionBase> Sections(PvfFile file, PvfGroup group)
	{
		ScriptFileParserNew scriptFileParserNew = new ScriptFileParserNew(file, group);
		scriptFileParserNew.PraseStructureMain();
		return scriptFileParserNew.Sections;
	}

	private static List<string> Values(PvfSection section, PvfGroup group)
	{
		List<string> list = new List<string>();
		int num = section.Children.Count - (section.HasEndSection() ? 1 : 0);
		for (int i = 1; i < num; i++)
		{
			if (!(section.Children[i] is PvfSection) && section.Children[i].Item != null)
			{
				list.Add(section.Children[i].Item.GetItemTextNotChar((PvfPack)(object)group));
			}
		}
		return list;
	}

	private static SolidColorBrush Brush(Color color)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush(color);
		((Freezable)solidColorBrush).Freeze();
		return solidColorBrush;
	}

	private static Dictionary<string, Brush> Read(PvfGroup group, PvfFile styles, PvfFile colors)
	{
		Dictionary<string, Brush> dictionary = new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase);
		foreach (PvfSection item in from x in Sections(colors, @group).OfType<PvfSection>()
			where x.GetSectionName() == "[COLOR LIST]"
			select x)
		{
			List<string> list = Values(item, group);
			for (int num = 0; num + 1 < list.Count; num += 2)
			{
				if (list[num + 1].Length == 8 && uint.TryParse(list[num + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result))
				{
					dictionary[list[num]] = Brush(Color.FromArgb((byte)(result >> 24), (byte)result, (byte)(result >> 8), (byte)(result >> 16)));
				}
			}
		}
		Dictionary<string, Brush> dictionary2 = new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (PvfSection item2 in from x in Sections(styles, @group).OfType<PvfSection>()
			where x.GetSectionName() == "[text info]"
			select x)
		{
			List<string> list2 = Values(item2, group);
			if (list2.Count != 1 || string.Equals(list2[0], "default", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			PvfSection pvfSection = item2.Children.OfType<PvfSection>().FirstOrDefault((PvfSection x) => x.GetSectionName() == "[color]");
			List<string> list3 = ((pvfSection == null) ? new List<string>() : Values(pvfSection, group));
			Brush brush = null;
			if (list3.Count == 1 && dictionary.TryGetValue(list3[0], out var value))
			{
				brush = value;
			}
			else if (list3.Count == 4)
			{
				byte[] array = new byte[4];
				bool flag = true;
				for (int num2 = 0; num2 < 4; num2++)
				{
					flag &= byte.TryParse(list3[num2], NumberStyles.Integer, CultureInfo.InvariantCulture, out array[num2]);
				}
				if (flag)
				{
					brush = Brush(Color.FromArgb(array[3], array[0], array[1], array[2]));
				}
			}
			if (dictionary2.TryGetValue(list2[0], out var value2) && ((object)value2)?.ToString() != ((object)brush)?.ToString())
			{
				hashSet.Add(list2[0]);
			}
			dictionary2[list2[0]] = brush;
		}
		foreach (KeyValuePair<string, Brush> item3 in dictionary2)
		{
			if (item3.Value != null && !hashSet.Contains(item3.Key))
			{
				dictionary[item3.Key] = item3.Value;
			}
		}
		return dictionary;
	}
}
