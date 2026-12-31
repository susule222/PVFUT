using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Cn100Outer;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Services.PvfParsingNew;

namespace PvfUtility.Equipment115;

public static class ComplexEffects
{
	private sealed class Budget
	{
		public int Nodes;

		public bool Stopped;
	}

	private const string IndexPath = "etc/115lvability/equipmentawakeningoption.lst";

	private const string BasePath = "etc/115lvability/";

	public static string Awakening(ScriptFileParserNew source, List<SectionBase> roots, PvfGroup group)
	{
		if (source.Sections != roots)
		{
			return "";
		}
		List<PvfSection> list = (from s in roots.OfType<PvfSection>()
			where s.GetSectionName() == "[equipment awakening option]"
			select s).ToList();
		if (list.Count == 0)
		{
			return "";
		}
		StringBuilder output = new StringBuilder();
		HashSet<int> seen = new HashSet<int>();
		bool headerWritten = false;
		void EnsureHeader()
		{
			if (!headerWritten)
			{
				output.AppendLine("【装备觉醒】");
				headerWritten = true;
			}
		}

		foreach (PvfSection item in list)
		{
			List<string> ids = DirectValues(item, group);
			if (ids.Count != 1 || !int.TryParse(ids[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var optionId))
			{
				EnsureHeader();
				output.AppendLine("选项格式异常");
				Render(output, item, group, 0, new Budget());
				continue;
			}
			if (!seen.Add(optionId))
			{
				continue;
			}
			try
			{
				if (((PvfPack)group).FileList == null || !((PvfPack)group).FileList.TryGetValue(IndexPath, out var indexFile) || indexFile == null)
				{
					EnsureHeader();
					output.AppendLine("索引缺失");
					continue;
				}
				ScriptFileParserNew indexParser = Parse(indexFile, group);
				List<string> paths = new List<string>();
				bool badIndex = indexParser.Sections.Count % 2 != 0;
				int i = 0;
				while (!badIndex && i + 1 < indexParser.Sections.Count)
				{
					SectionBase sId = indexParser.Sections[i];
					SectionBase sPath = indexParser.Sections[i + 1];
					if (sId is PvfSection || sId.Item == null || (int)sId.Item.Type != 2 || sPath is PvfSection || sPath.Item == null || (int)sPath.Item.Type != 7)
					{
						badIndex = true;
						break;
					}
					if (sId.Item.Data == optionId)
					{
						string? rawPath = sPath.Item.GetItemTextNotChar((PvfPack)(object)group);
						if (!string.IsNullOrWhiteSpace(rawPath))
						{
							paths.Add(rawPath);
						}
					}
					i += 2;
				}
				if (badIndex)
				{
					EnsureHeader();
					output.AppendLine("索引格式异常");
					continue;
				}
				List<string> distinct = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
				if (distinct.Count != 1)
				{
					EnsureHeader();
					output.AppendLine(distinct.Count == 0 ? "未找到觉醒选项" : "觉醒选项存在冲突");
					continue;
				}
				string? resolved = ResolvePath(distinct[0]);
				if (resolved == null)
				{
					EnsureHeader();
					output.AppendLine("觉醒路径无效");
					continue;
				}
				if (!((PvfPack)group).FileList.TryGetValue(resolved, out var targetFile) || targetFile == null)
				{
					EnsureHeader();
					output.AppendLine("觉醒文件缺失");
					continue;
				}
				ScriptFileParserNew targetParser = Parse(targetFile, group);
				if (targetParser.Sections.Count == 0)
				{
					EnsureHeader();
					output.AppendLine("觉醒参数为空");
					continue;
				}
				StringBuilder body = new StringBuilder();
				Budget budget = new Budget();
				foreach (SectionBase section in targetParser.Sections)
				{
					if (budget.Stopped)
					{
						break;
					}
					if (section is PvfSection pvfSection)
					{
						string secName = pvfSection.GetSectionName();
						if (secName == "[grade]")
						{
							continue;
						}
						if (secName == "[parameter]" && IsLeafParameter(pvfSection))
						{
							AppendCompactParameter(body, pvfSection, group);
							continue;
						}
					}
					Render(body, section, group, 0, budget);
				}
				if (body.Length > 0)
				{
					EnsureHeader();
					output.Append(body);
				}
			}
			catch (Exception ex)
			{
				EnsureHeader();
				output.AppendLine("觉醒读取失败（" + ex.GetType().Name + "）");
			}
		}
		return output.ToString();
	}

	private static bool IsLeafParameter(PvfSection section)
	{
		if (section.Children == null)
		{
			return true;
		}
		int end = section.Children.Count - (section.HasEndSection() ? 1 : 0);
		for (int i = 1; i < end; i++)
		{
			if (section.Children[i] is PvfSection child && child.Children != null)
			{
				int cEnd = child.Children.Count - (child.HasEndSection() ? 1 : 0);
				for (int j = 1; j < cEnd; j++)
				{
					if (child.Children[j] is PvfSection)
					{
						return false;
					}
				}
			}
		}
		return true;
	}

	private static void AppendCompactParameter(StringBuilder body, PvfSection param, PvfGroup group)
	{
		if (param.Children == null)
		{
			return;
		}
		string? level = null;
		List<string> stats = new List<string>();
		int end = param.Children.Count - (param.HasEndSection() ? 1 : 0);
		for (int i = 1; i < end; i++)
		{
			if (!(param.Children[i] is PvfSection child))
			{
				continue;
			}
			string tag = child.GetSectionName();
			List<string> vals = DirectValues(child, group);
			if (vals.Count == 0 || vals.All(string.IsNullOrWhiteSpace))
			{
				continue;
			}
			if (tag == "[level]")
			{
				level = vals[0].Trim();
				continue;
			}
			string joined = string.Join(" | ", vals);
			string entry = tag switch
			{
				"[skill bonus rate]" => "技攻 " + joined + (vals.Count == 1 ? "%" : ""),
				"[equipment buff]" => "增益 " + joined,
				"[equipment damage]" => "装伤 " + joined,
				"[fame value]" => "名望 " + joined,
				"[set point]" => "积分 " + joined,
				"[set point value]" => "积分 " + joined,
				_ => Label(tag) + " " + joined,
			};
			stats.Add(entry);
		}
		if (stats.Count == 0)
		{
			return;
		}
		if (!string.IsNullOrEmpty(level))
		{
			body.Append(level).Append("阶：");
		}
		body.AppendLine(string.Join(" / ", stats));
	}

	private static ScriptFileParserNew Parse(PvfFile file, PvfGroup group)
	{
		Cn100.EnsureFileData(file);
		ScriptFileParserNew parser = new ScriptFileParserNew(file, group);
		parser.PraseStructureMain();
		return parser;
	}

	private static string? ResolvePath(string value)
	{
		string text = value.Trim().Replace('\\', '/').ToLowerInvariant();
		if (text.StartsWith('/') || text.Contains(':') || text.Split('/').Any((string s) => s == ".." || s == "."))
		{
			return null;
		}
		if (!text.StartsWith("etc/", StringComparison.Ordinal))
		{
			return BasePath + text;
		}
		return text;
	}

	private static List<string> DirectValues(PvfSection section, PvfGroup group)
	{
		List<string> list = new List<string>();
		if (section.Children == null)
		{
			return list;
		}
		int num = section.Children.Count - (section.HasEndSection() ? 1 : 0);
		for (int i = 1; i < num; i++)
		{
			SectionBase sectionBase = section.Children[i];
			if (!(sectionBase is PvfSection) && sectionBase.Item != null)
			{
				ScriptItem? scriptItem = (((int)sectionBase.Item.Type == 9 && i + 1 < num) ? section.Children[i + 1].Item : null);
				list.Add(Entry.Normalize(sectionBase.Item.GetItemTextNotChar((PvfPack)(object)group, scriptItem)) ?? "");
				if (scriptItem != null)
				{
					i++;
				}
			}
		}
		return list;
	}

	private static string Label(string tag)
	{
		return tag switch
		{
			"[parameter]" => "阶段",
			"[level]" => "阶",
			"[skill bonus rate]" => "技攻",
			"[equipment buff]" => "增益",
			"[equipment damage]" => "装伤",
			"[fame value]" => "名望",
			"[set point]" => "积分",
			"[set point value]" => "积分",
			_ => tag,
		};
	}

	private static void Render(StringBuilder output, SectionBase node, PvfGroup group, int depth, Budget budget)
	{
		if (budget.Stopped)
		{
			return;
		}
		if (depth > 12 || ++budget.Nodes > 400 || output.Length > 16000)
		{
			output.AppendLine("……（已省略）");
			budget.Stopped = true;
			return;
		}
		string indent = new string(' ', Math.Min(depth, 12) * 2);
		if (!(node is PvfSection pvfSection))
		{
			if (node.Item != null)
			{
				output.Append(indent).AppendLine(Entry.Normalize(node.Item.GetItemTextNotChar((PvfPack)(object)group)));
			}
			return;
		}
		bool hasChildSections = pvfSection.Children != null && pvfSection.Children.Any((SectionBase n) => n is PvfSection);
		string sectionName = pvfSection.GetSectionName();
		output.Append(indent).Append(Label(sectionName));
		if (!hasChildSections)
		{
			List<string> list = DirectValues(pvfSection, group);
			if (list.Count > 0)
			{
				output.Append(' ').Append(string.Join(" | ", list));
				if (sectionName == "[skill bonus rate]" && list.Count == 1)
				{
					output.Append('%');
				}
			}
			output.AppendLine();
			return;
		}
		output.AppendLine();
		int end = pvfSection.Children!.Count - (pvfSection.HasEndSection() ? 1 : 0);
		for (int i = 1; i < end; i++)
		{
			SectionBase child = pvfSection.Children[i];
			if (child is PvfSection)
			{
				Render(output, child, group, depth + 1, budget);
			}
			else if (child.Item != null)
			{
				ScriptItem? scriptItem = (((int)child.Item.Type == 9 && i + 1 < end) ? pvfSection.Children[i + 1].Item : null);
				output.Append(indent).Append("  ").AppendLine(Entry.Normalize(child.Item.GetItemTextNotChar((PvfPack)(object)group, scriptItem)));
				if (scriptItem != null)
				{
					i++;
				}
			}
		}
	}
}
