using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using PvfCode;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Models.Pvf.Enums.Stackable;
using PvfCode.Services.PreviewPvfFileFolder;
using PvfCode.Services.PvfParsingNew;

namespace PvfUtility.Equipment115;

public static class Entry
{
	private static readonly string[] Stats = new string[4] { "[physical attack]", "[magical attack]", "[physical defense]", "[magical defense]" };

	public static object? RenderStc(object target, object? value)
	{
		if (!(target is TextBlock target2))
		{
			return null;
		}
		return StcRenderer.Render(target2, value as string);
	}

	public static string? Normalize(object? input)
	{
		return (input as string)?.Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\r", "\n");
	}

	private static List<SectionBase>? Combat(List<SectionBase>? sections)
	{
		if (sections == null)
		{
			return null;
		}
		foreach (SectionBase section in sections)
		{
			if (section.GetSectionName() == "[combat specific info]")
			{
				return section.Children;
			}
		}
		return null;
	}

	public static object? WhiteSections(object parser, object? sections, object pvf)
	{
		if (!(sections is List<SectionBase> list))
		{
			return sections;
		}
		List<SectionBase>? list2 = Combat(list);
		if (list2 == null)
		{
			return sections;
		}
		List<SectionBase>? list3 = null;
		string[] stats = Stats;
		foreach (string text in stats)
		{
			SectionBase? sectionBase = null;
			foreach (SectionBase item in list2)
			{
				if (item.GetSectionName() == text && item.Children.Count >= 2)
				{
					sectionBase = item;
					break;
				}
			}
			if (sectionBase == null)
			{
				continue;
			}
			if (list3 == null)
			{
				list3 = new List<SectionBase>(list);
			}
			for (int num = list3.Count - 1; num >= 0; num--)
			{
				if (list3[num].GetSectionName() == text)
				{
					list3.RemoveAt(num);
				}
			}
			list3.Add(sectionBase);
		}
		return list3 ?? sections;
	}

	public static string? BlueText(object parser, object? sections, object pvf, object? original)
	{
		string? text = Normalize(original);
		ScriptFileParserNew? p = parser as ScriptFileParserNew;
		List<SectionBase>? roots;
		PvfGroup? group;
		List<SectionBase>? combat;
		StringBuilder result;
		if (p != null)
		{
			roots = sections as List<SectionBase>;
			if (roots != null)
			{
				group = pvf as PvfGroup;
				if (group != null)
				{
					combat = Combat(roots);
					result = new StringBuilder(text ?? "");
					Add("[equipment damage]", "装备伤害：", preferCombat: true);
					Add("[equipment buff]", "增益量：", preferCombat: true);
					Add("[fame value]", "冒险家名望：");
					Add("[skill bonus rate]", "技能攻击力：", preferCombat: true, "%");
					string[] array = new string[4] { "附加力量", "附加智力", "附加体力", "附加精神" };
					int i;
					for (i = 0; i < Stats.Length; i++)
					{
						if (combat == null || !combat.Any((SectionBase s) => s.GetSectionName() == Stats[i] && s.Children.Count >= 2))
						{
							AddSigned("[add " + Stats[i].Substring(1), array[i]);
						}
					}
					AddSigned("[HP MAX rate]", "HP最大值", "%");
					AddSigned("[MP MAX rate]", "MP最大值", "%");
					if (roots == p.Sections)
					{
						string value;
						try
						{
							value = ComplexEffects.Awakening(p, roots, group);
						}
						catch (Exception ex)
						{
							value = "【装备觉醒】\n读取失败（" + ex.GetType().Name + "）";
						}
						if (!string.IsNullOrEmpty(value))
						{
							if (result.Length > 0 && result[result.Length - 1] != '\n')
							{
								result.AppendLine();
							}
							result.Append(value);
						}
					}
					string final = result.ToString().TrimEnd('\r', '\n');
					return final.Length == 0 ? null : final;
				}
			}
		}
		return text;
		void Add(string tag, string label, bool preferCombat = false, string suffix = "")
		{
			string? val = null;
			bool flag = preferCombat && combat != null && p.GetSectionValue(group, tag, combat, out val);
			if (!flag)
			{
				flag = p.GetSectionValue(group, tag, roots, out val);
			}
			val = Normalize(val);
			if (flag && !string.IsNullOrWhiteSpace(val) && !FormatHelpers.IsZero(val))
			{
				if (result.Length > 0 && result[result.Length - 1] != '\n')
				{
					result.AppendLine();
				}
				result.Append(label).Append(val.Trim()).Append(suffix).AppendLine();
			}
		}
		void AddSigned(string tag, string label, string suffix = "")
		{
			if (p.GetSectionValue(group, tag, roots, out string? val))
			{
				string? line = FormatHelpers.Signed(label, Normalize(val), suffix);
				FormatHelpers.AppendLine(result, line);
			}
		}
	}

	public static string? FormatWhite(object parser, object? sections, object pvf)
	{
		if (parser is ScriptFileParserNew p && pvf is PvfGroup g)
			return FormatHelpers.FormatWhite(p, sections as List<SectionBase>, g);
		return null;
	}

	public static string? FormatBlue(object parser, object? sections, object pvf)
	{
		if (parser is ScriptFileParserNew p && pvf is PvfGroup g)
			return FormatHelpers.FormatBlue(p, sections as List<SectionBase>, g);
		return null;
	}

	public static string? ItemGroupNameStr(object file, object pvf)
	{
		if (file is PvfFile f && pvf is PvfGroup g)
			return FormatHelpers.GetItemGroupNameStr(f, g);
		return null;
	}

	public static object? EquipmentTypeEnum(object file, object pvf)
	{
		if (file is PvfFile f && pvf is PvfGroup g)
			return FormatHelpers.GetEquipmentTypeEnum(f, g);
		return null;
	}

	public static bool IsAvatar(object file, object pvf)
	{
		if (file is PvfFile f && pvf is PvfGroup g)
			return FormatHelpers.GetIsAvatar(f, g);
		return false;
	}

	public static string? UsableJobStr(object file, object pvf)
	{
		if (file is PvfFile f && pvf is PvfGroup g)
			return FormatHelpers.GetUsableJobStr(f, g);
		return null;
	}

	public static string? AttachTypeStr(object file, object pvf)
	{
		if (file is PvfFile f && pvf is PvfGroup g)
			return FormatHelpers.GetAttachTypeStr(f, g);
		return null;
	}

	public static string CleanItemName(object? raw)
	{
		return FormatHelpers.CleanItemName(raw);
	}

	public static object? StackableType(object file, object pvf)
	{
		if (file is PvfFile f && pvf is PvfGroup g)
			return FormatHelpers.GetStackableType(f, g);
		return null;
	}

	public static string? StackableTypeToGameText(object file, object pvf)
	{
		if (file is PvfFile f && pvf is PvfGroup g)
			return FormatHelpers.GetStackableTypeToGameText(f, g);
		return null;
	}

	public static string? JoinBlocks(object? a, object? b)
	{
		return FormatHelpers.JoinBlocks(a as string, b as string);
	}

	public static string? EnchantEquipPartsText(object? partsObj)
	{
		return FormatHelpers.EnchantEquipPartsText(partsObj as List<string>);
	}

	public static string? EnchantBlueText(object parserObj, object fileObj, object pvfObj)
	{
		if (parserObj is ScriptFileParserNew p && fileObj is PvfFile f && pvfObj is PvfGroup g)
			return FormatHelpers.EnchantBlueText(p, f, g);
		return null;
	}

	public static void ParsePieceSetSkillDataUp(object psaObj, object sectionObj, object pvfObj)
	{
		if (psaObj is PieceSetAbility psa && sectionObj is PvfSection sec && pvfObj is PvfGroup g)
			FormatHelpers.ParsePieceSetSkillDataUp(psa, sec, g);
	}

	public static string PieceSetText(object psaObj)
	{
		if (psaObj is PieceSetAbility psa)
			return FormatHelpers.PieceSetText(psa);
		return "";
	}

	public static void PostInitEquGroup(object vmObj)
	{
		if (vmObj is FilePreviewData_Equ vm)
			FormatHelpers.PostInitEquGroup(vm);
	}
}
