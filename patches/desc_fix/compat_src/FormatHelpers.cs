using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Cn100Outer;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Attributes;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Models.Pvf.Enums.Stackable;
using PvfCode.Services.PreviewPvfFileFolder;
using PvfCode.Services.PvfParsingNew;

namespace PvfUtility.Equipment115;

internal static class FormatHelpers
{
	private static readonly Dictionary<string, string> ModernItemGroupNames = new(StringComparer.OrdinalIgnoreCase)
	{
		["anchor"] = "枪锚",
		["ebow"] = "妖影弓",
		["cbow"] = "强攻弩",
		["lbow"] = "玄机弓",
		["sbow"] = "神弦弓",
		["pbow"] = "嵌合弓",
		["pike"] = "长枪",
		["halberd"] = "战戟",
		["beamspear"] = "光枪",
		["javelin"] = "暗矛",
		["lblade"] = "长刀",
		["mswd"] = "重剑",
		["sblade"] = "小太刀",
		["coreswd"] = "源力剑",
		["chakraweapon"] = "苦无",
		["shield"] = "盾牌",
		["earring"] = "耳环",
		["talisman"] = "护石",
		["amalgamation stone"] = "融合石",
		["oath"] = "誓约",
		["primer"] = "星蕴石",
		["charm"] = "护符",
		["odd"] = "奇异装备",
	};

	private static readonly Dictionary<string, int> ModernEquipTypes = new(StringComparer.OrdinalIgnoreCase)
	{
		["[weapon avatar]"] = 27,
		["[talisman]"] = 28,
		["[earring]"] = 29,
		["[amalgamation stone]"] = 30,
		["[oath]"] = 31,
		["[primer]"] = 32,
		["[flag]"] = 33,
		["[charm]"] = 34,
		["[name tag]"] = 35,
		["[support weapon]"] = 36,
		["[odd]"] = 37,
		["[skill weapon]"] = 38,
		["[skill coat]"] = 39,
	};

	private static readonly Dictionary<string, string> AllJobNames = new(StringComparer.OrdinalIgnoreCase)
	{
		["[all]"] = "通用",
		["[common]"] = "通用",
		["[swordman]"] = "鬼剑士",
		["[fighter]"] = "女格斗家",
		["[gunner]"] = "男神枪手",
		["[mage]"] = "女魔法师",
		["[priest]"] = "男圣职者",
		["[at gunner]"] = "女神枪手",
		["[thief]"] = "暗夜使者",
		["[at fighter]"] = "男格斗家",
		["[at mage]"] = "男魔法师",
		["[demonic swordman]"] = "黑暗武士",
		["[creator mage]"] = "缔造者",
		["[at swordman]"] = "女鬼剑士",
		["[knight]"] = "守护者",
		["[demonic lancer]"] = "魔枪士",
		["[at priest]"] = "女圣职者",
		["[gun blader]"] = "枪剑士",
		["[archer]"] = "弓箭手",
		["[imperial knight]"] = "帝国骑士",
	};

	private static readonly Dictionary<string, string> SkillDirs = new(StringComparer.OrdinalIgnoreCase)
	{
		["[all]"] = "skill/swordman",
		["[common]"] = "skill/swordman",
		["[swordman]"] = "skill/swordman",
		["[fighter]"] = "skill/fighter",
		["[gunner]"] = "skill/gunner",
		["[mage]"] = "skill/mage",
		["[priest]"] = "skill/priest",
		["[at gunner]"] = "skill/atgunner",
		["[thief]"] = "skill/thief",
		["[at fighter]"] = "skill/atfighter",
		["[at mage]"] = "skill/atmage",
		["[demonic swordman]"] = "skill/demonicswordman",
		["[creator mage]"] = "skill/creatormage",
		["[at swordman]"] = "skill/atswordman",
		["[knight]"] = "skill/knight",
		["[demonic lancer]"] = "skill/demoniclancer",
		["[at priest]"] = "skill/atpriest",
		["[gun blader]"] = "skill/gunblader",
		["[archer]"] = "skill/archer",
		["[imperial knight]"] = "skill/imperialknight",
	};

	private static readonly Dictionary<string, string> ModernStackableText = new(StringComparer.OrdinalIgnoreCase)
	{
		["[rune]"] = "符文",
		["[flag gem]"] = "守护珠",
		["[compass]"] = "罗盘",
		["[legacy]"] = "护石/符文礼盒",
		["[coupon]"] = "优惠券",
		["[dungeon and life recipe]"] = "设计图",
		["[aeterna recipe]"] = "设计图",
		["[avatar gift]"] = "装扮兑换券",
		["[primeval legacy item change tickets]"] = "变更券",
		["[monster tarot card]"] = "塔罗牌",
		["[gold kaleido]"] = "品级调整箱",
		["[achievement item]"] = "成就道具",
		["[quest receive]"] = "任务",
		["[couple room item]"] = "材料",
		["[virtual]"] = "材料",
		["[guild contents]"] = "材料",
		["[random disguise]"] = "消耗品",
		["[getitem use action]"] = "消耗品",
		["[random reward item]"] = "消耗品",
		["[dungeon and life booster]"] = "消耗品",
		["[random upgradable legacy]"] = "消耗品",
		["[scale effect]"] = "消耗品",
		["[booster selection]"] = "消耗品",
		["[booster item crafting]"] = "消耗品",
		["[item upgrad buff usual upgrade]"] = "消耗品",
		["[item upgrad buff amplify upgrade]"] = "消耗品",
		["[auto use special buff]"] = "消耗品",
		["[waste instant item]"] = "消耗品",
		["[new lucky box]"] = "消耗品",
		["[lucky box]"] = "消耗品",
		["[consumption]"] = "消耗品",
		["[grouped random box]"] = "消耗品",
		["[smart drop]"] = "消耗品",
		["[roulette buff]"] = "消耗品",
		["[npc teleport potion]"] = "消耗品",
		["[remodel lottery]"] = "消耗品",
		["[unlimited waste]"] = "消耗品",
		["[quiz item]"] = "消耗品",
		["[town status potion]"] = "消耗品",
		["[motion usable]"] = "消耗品",
		["[creature skill]"] = "消耗品",
		["[creature food]"] = "消耗品",
		["[avatar random box]"] = "消耗品",
		["[avatar]"] = "消耗品",
		["[booster]"] = "消耗品",
		["[recipe]"] = "设计图",
		["[title]"] = "称号",
		["[quest]"] = "任务",
		["[material]"] = "材料",
		["[etc]"] = "材料",
	};

	public static bool ParseNumber(string? raw, out double val)
	{
		val = 0;
		if (string.IsNullOrWhiteSpace(raw))
			return false;
		return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val);
	}

	public static bool IsZero(string? raw)
	{
		return ParseNumber(raw, out double v) && Math.Abs(v) < 1e-9;
	}

	public static string FormatNum(double val)
	{
		if (Math.Abs(val) < 1e-9) return "0";
		return val.ToString("0.##", CultureInfo.InvariantCulture);
	}

	public static string? Signed(string label, string? rawVal, string suffix = "")
	{
		if (string.IsNullOrWhiteSpace(rawVal)) return null;
		string trimmed = rawVal.Trim();
		if (ParseNumber(trimmed, out double d))
		{
			if (Math.Abs(d) < 1e-9) return null;
			string sign = d < 0 ? "-" : "+";
			return $"{label} {sign}{FormatNum(Math.Abs(d))}{suffix}";
		}
		if (trimmed.StartsWith("-", StringComparison.Ordinal) || trimmed.StartsWith("+", StringComparison.Ordinal))
			return $"{label} {trimmed}{suffix}";
		return $"{label} +{trimmed}{suffix}";
	}

	public static string? SignedScaled(string label, string? rawVal, double scale, string suffix = "")
	{
		if (!ParseNumber(rawVal, out double d)) return null;
		double v = d * scale;
		if (Math.Abs(v) < 1e-9) return null;
		string sign = v < 0 ? "-" : "+";
		return $"{label} {sign}{FormatNum(Math.Abs(v))}{suffix}";
	}

	public static void AppendLine(StringBuilder sb, string? line)
	{
		if (string.IsNullOrEmpty(line)) return;
		if (sb.Length > 0 && sb[sb.Length - 1] != '\n')
			sb.AppendLine();
		sb.AppendLine(line);
	}

	public static string? FormatWhite(ScriptFileParserNew parser, List<SectionBase>? sections, PvfGroup pvf)
	{
		var effective = Entry.WhiteSections(parser, sections, pvf) as List<SectionBase>;
		if (effective == null) return null;
		var sb = new StringBuilder();
		void AddVal(string tag, string label)
		{
			if (parser.GetSectionValue(pvf, tag, effective, out string? val))
				AppendLine(sb, Signed(label, val));
		}
		void AddArr0(string tag, string label)
		{
			var sec = effective.FirstOrDefault(it => it.GetSectionName() == tag);
			if (parser.GetSectionValueArray(sec, out List<string> arr) && arr.Count >= 1)
				AppendLine(sb, Signed(label, arr[0]));
		}
		AddVal("[equipment physical attack]", "物理攻击力");
		AddVal("[equipment magical attack]", "魔法攻击力");
		AddVal("[separate attack]", "独立攻击力");
		AddArr0("[equipment magical defense]", "魔法防御力");
		AddArr0("[equipment physical defense]", "物理防御力");
		AddVal("[magical attack]", "智力");
		AddVal("[magical defense]", "精神");
		AddVal("[physical attack]", "力量");
		AddVal("[physical defense]", "体力");
		AddVal("[anti evil]", "抗魔值");
		string res = sb.ToString().TrimEnd('\r', '\n');
		return res.Length == 0 ? null : res;
	}

	public static string? FormatBlue(ScriptFileParserNew parser, List<SectionBase>? sections, PvfGroup pvf)
	{
		var sb = new StringBuilder();
		if (sections != null)
		{
			void AddRegen(string tag, string kind)
			{
				if (parser.GetSectionValue(pvf, tag, sections, out string? val) && ParseNumber(val, out double d) && Math.Abs(d) >= 1e-9)
				{
					AppendLine(sb, $"每分钟恢复{FormatNum(d * 3.0)}{kind} (实际效果{FormatNum(d * 11.0)})");
				}
			}
			void AddMax(string tag, string label)
			{
				if (parser.GetSectionValue(pvf, tag, sections, out string? val) && ParseNumber(val, out double d) && Math.Abs(d) >= 1e-9)
				{
					string sign = d < 0 ? "-" : "+";
					double abs = Math.Abs(d);
					AppendLine(sb, $"{label} {sign}{FormatNum(abs)} (实际效果 {sign}{FormatNum(abs * 1.73)})");
				}
			}
			void AddSigned(string tag, string label, string suffix = "")
			{
				if (parser.GetSectionValue(pvf, tag, sections, out string? val))
					AppendLine(sb, Signed(label, val, suffix));
			}
			void AddScaled(string tag, string label, double scale, string suffix = "")
			{
				if (parser.GetSectionValue(pvf, tag, sections, out string? val))
					AppendLine(sb, SignedScaled(label, val, scale, suffix));
			}

			AddRegen("[MP regen speed]", "MP");
			AddRegen("[HP regen speed]", "HP");
			AddMax("[HP MAX]", "HP最大值");
			AddMax("[MP MAX]", "MP最大值");
			AddSigned("[hit recovery]", "硬直");
			AddSigned("[rigidity]", "僵直度");

			// Elemental property
			var elemSec = sections.FirstOrDefault(it => it.GetSectionName() == "[elemental property]");
			if (elemSec != null && parser.GetSectionStringArray(elemSec, out List<string> elemArr))
			{
				foreach (var e in elemArr)
				{
					string? label = e switch
					{
						"[fire element]" => "火属性攻击",
						"[water element]" => "冰属性攻击",
						"[light element]" => "光属性攻击",
						"[dark element]" => "暗属性攻击",
						_ => null,
					};
					AppendLine(sb, label);
				}
			}

			AddScaled("[attack speed]", "攻击速度", 0.1, "%");
			AddScaled("[cast speed]", "施放速度", 0.1, "%");
			AddScaled("[move speed]", "移动速度", 0.1, "%");
			AddSigned("[physical critical hit]", "物理暴击率", "%");
			AddSigned("[magical critical hit]", "魔法暴击率", "%");
			AddScaled("[inventory limit]", "负重上限", 0.001, "kg");
			AddSigned("[fire attack]", "火属性强化");
			AddSigned("[dark attack]", "暗属性强化");
			AddSigned("[water attack]", "冰属性强化");
			AddSigned("[light attack]", "光属性强化");
			AddSigned("[all elemental attack]", "所有属性强化");
			AddSigned("[fire resistance]", "火属性抗性");
			AddSigned("[dark resistance]", "暗属性抗性");
			AddSigned("[light resistance]", "光属性抗性");
			AddSigned("[water resistance]", "冰属性抗性");
			AddSigned("[slow resistance]", "减速抗性");
			AddSigned("[freeze resistance]", "冰冻抗性");
			AddSigned("[poison resistance]", "中毒抗性");
			AddSigned("[stun resistance]", "眩晕抗性");
			AddSigned("[curse resistance]", "诅咒抗性");
			AddSigned("[blind resistance]", "失明抗性");
			AddSigned("[lightning resistance]", "感电抗性");
			AddSigned("[stone resistance]", "石化抗性");
			AddSigned("[sleep resistance]", "睡眠抗性");
			AddSigned("[burn resistance]", "灼伤抗性");
			AddSigned("[bleeding resistance]", "流血抗性");
			AddSigned("[piercing resistance]", "穿刺抗性");
			AddSigned("[confuse resistance]", "混乱抗性");
			AddSigned("[hold resistance]", "束缚抗性");
			AddSigned("[all elemental resistance]", "所有属性抗性");
			AddSigned("[all activestatus resistance]", "所有异常状态抗性");
			AddScaled("[stuck resistance]", "回避率", 0.1, "%");

			// [stuck] is inverted: negative [stuck] => positive 命中率
			if (parser.GetSectionValue(pvf, "[stuck]", sections, out string? stuckVal) && ParseNumber(stuckVal, out double stuckD))
			{
				double hitRate = -stuckD;
				if (Math.Abs(hitRate) >= 1e-9)
				{
					string sign = hitRate < 0 ? "-" : "+";
					AppendLine(sb, $"命中率 {sign}{FormatNum(Math.Abs(hitRate))}%");
				}
			}

			AddSigned("[jump power]", "跳跃力");
			AppendItemAura(sb, sections, pvf);
			AddScaled("[room list move speed rate]", "城镇内移动速度", 100.0, "%");
			AppendSkillLevelUp(sb, parser, sections, pvf);
		}

		string? orig = sb.Length > 0 ? sb.ToString().TrimEnd('\r', '\n') : null;
		return Entry.BlueText(parser, sections, pvf, orig);
	}

	private static void AppendItemAura(StringBuilder sb, List<SectionBase> sections, PvfGroup pvf)
	{
		foreach (var sec in sections.OfType<PvfSection>().Where(s => s.GetSectionName() == "[item aura]"))
		{
			if (sec.Children == null || sec.Children.Count < 5) continue;
			var c1 = sec.Children[1].Item;
			var c3 = sec.Children[3].Item;
			var c4 = sec.Children[4].Item;
			if (c1 == null || c3 == null || c4 == null) continue;
			if ((int)c1.Type != 7 || (int)c3.Type != 2 || (int)c4.Type != 2) continue;

			string cmd = c1.GetItemTextNotChar((PvfPack)(object)pvf) ?? "";
			int val1 = c3.Data;
			int val2 = c4.Data;
			if (val1 == 0) continue;

			string? desc = cmd switch
			{
				"physical defense" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的体力。",
				"magical defense" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的精神。",
				"physical attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的力量。",
				"magical attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的智力。",
				"equipment physical attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的物理攻击力。",
				"equipment magical attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的魔法攻击力。",
				"equipment physical defense" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的物理防御力。",
				"equipment magical defense" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的魔法防御力。",
				"fire attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的火属性强化。",
				"water attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的冰属性强化。",
				"light attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的光属性强化。",
				"dark attack" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的暗属性强化。",
				"fire resistance" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的火属性抗性。",
				"water resistance" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的冰属性抗性。",
				"light resistance" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的光属性抗性。",
				"dark resistance" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的暗属性抗性。",
				"all elemental resistance" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的所有属性抗性。",
				"all activestatus resistance" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的所有异常状态抗性。",
				"blind resistance" => $"  装备时，使{val2}px范围内队员的失明抗性增加{val1}点。",
				"sleep resistance" => $"  装备时，使{val2}px范围内队员的睡眠抗性增加{val1}点。",
				"curse resistance" => $"  装备时，使{val2}px范围内队员的诅咒抗性增加{val1}点。",
				"stone resistance" => $"  装备时，使{val2}px范围内队员的石化抗性增加{val1}点。",
				"stun resistance" => $"  装备时，使{val2}px范围内队员的眩晕抗性增加{val1}点。",
				"hold resistance" => $"  装备时，使{val2}px范围内队员的束缚抗性增加{val1}点。",
				"slow resistance" => $"  装备时，使{val2}px范围内队员的缓速抗性增加{val1}点。",
				"freeze resistance" => $"  装备时，使{val2}px范围内队员的冰冻抗性增加{val1}点。",
				"poison resistance" => $"  装备时，使{val2}px范围内队员的中毒抗性增加{val1}点。",
				"bleeding resistance" => $"  装备时，使{val2}px范围内队员的出血抗性增加{val1}点。",
				"confuse resistance" => $"  装备时，使{val2}px范围内队员的混乱抗性增加{val1}点。",
				"lightning resistance" => $"  装备时，使{val2}px范围内队员的感电抗性增加{val1}点。",
				"jump power" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的跳跃力。",
				"move speed" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的移动速度。",
				"cast speed" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的施放速度。",
				"attack speed" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的攻击速度。",
				"physical critical hit" => $"  装备时，可以使{val2}px范围内的队员增加{val1}%的物理暴击率。",
				"magicalcritical hit" => $"  装备时，可以使{val2}px范围内的队员增加{val1}%的魔法暴击率。",
				"magical critical hit" => $"  装备时，可以使{val2}px范围内的队员增加{val1}%的魔法暴击率。",
				"hp max" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的HP。",
				"mp max" => $"  装备时，可以使{val2}px范围内的队员增加{val1}的MP。",
				"hp regen rate" => $"  装备时，可以使{val2}px范围内的队员每分钟恢复{val1}的HP。",
				_ => null,
			};
			AppendLine(sb, desc);
		}
	}

	private static void AppendSkillLevelUp(StringBuilder sb, ScriptFileParserNew parser, List<SectionBase> sections, PvfGroup pvf)
	{
		if (!parser.GetSkillLevelup(sections, out List<SkillLevelupData> items) || items == null || items.Count == 0)
			return;
		foreach (var item in items)
		{
			string? jobTag = item.JobType;
			if (string.IsNullOrEmpty(jobTag)) continue;
			if (!SkillDirs.TryGetValue(jobTag, out string? skillDir))
			{
				// Unknown job tag: skip silently instead of printing error and breaking subsequent items
				continue;
			}
			if (item.UpLevel == 0) continue;
			string? skillPath = ((PvfPack)pvf).ListFileTable.ItemCodeConvertFilePath(skillDir, item.SkillId);
			string skillName;
			if (skillPath == null)
			{
				skillName = $"技能#{item.SkillId}";
			}
			else
			{
				skillName = ((PvfPack)pvf).GetItemName(skillPath);
				if (string.IsNullOrEmpty(skillName))
					skillName = $"技能#{item.SkillId}";
			}
			string jobName = AllJobNames.TryGetValue(jobTag, out var jn) ? jn : jobTag;
			string sign = item.UpLevel < 0 ? "-" : "+";
			AppendLine(sb, $"[{skillName}]技能lv {sign}{Math.Abs(item.UpLevel)}  [{jobName}]");
		}
	}

	public static string? GetItemGroupNameStr(PvfFile file, PvfGroup pvf)
	{
		if (file.GetItemGroupName((PvfPack)(object)pvf, out ItemGroupName? g) && g.HasValue)
			return g.Value.ToString();
		if (file.GetSectionStringValue("[item group name]", (PvfPack)(object)pvf, out string? raw) && !string.IsNullOrWhiteSpace(raw))
		{
			if (ModernItemGroupNames.TryGetValue(raw.Trim(), out string? mapped))
				return mapped;
		}
		return null;
	}

	public static EquipmentType? GetEquipmentTypeEnum(PvfFile file, PvfGroup pvf)
	{
		if (file.GetEquipmentType((PvfPack)(object)pvf, out EquipmentType? eq) && eq.HasValue)
			return eq;
		if (file.GetSectionStringValue("[equipment type]", (PvfPack)(object)pvf, out string? raw) && !string.IsNullOrWhiteSpace(raw))
		{
			if (ModernEquipTypes.TryGetValue(raw.Trim(), out int val))
				return (EquipmentType)val;
		}
		return null;
	}

	public static bool GetIsAvatar(PvfFile file, PvfGroup pvf)
	{
		var eq = GetEquipmentTypeEnum(file, pvf);
		if (!eq.HasValue) return false;
		int v = (int)eq.Value;
		return v >= 17 && v <= 27;
	}

	private static List<string> ReadBinarySectionStrings(PvfFile file, PvfGroup pvf, string sectionName)
	{
		var list = new List<string>();
		Cn100.EnsureFileData(file);
		byte[]? data = file.Data;
		int len = file.DataLen;
		if (data == null || len < 7) return list;
		int secId = ((PvfPack)pvf).Strtable.GetStringTableId(sectionName);
		if (secId == -1) return list;
		if (!file.FindSectionIndex(secId, out int idx)) return list;
		for (int i = idx + 5; i + 4 < len; i += 5)
		{
			byte t = data[i];
			if (t == 5) break;
			if (t == 7)
			{
				int strId = BitConverter.ToInt32(data, i + 1);
				string s = ((PvfPack)pvf).Strtable.GetStringItem(strId);
				if (!string.IsNullOrEmpty(s))
					list.Add(s);
			}
		}
		return list;
	}

	public static string? GetUsableJobStr(PvfFile file, PvfGroup pvf)
	{
		var rawJobs = ReadBinarySectionStrings(file, pvf, "[usable job]");
		if (rawJobs.Count == 0) return null;
		var names = new List<string>();
		foreach (var j in rawJobs)
		{
			if (AllJobNames.TryGetValue(j.Trim(), out string? label))
			{
				if (!names.Contains(label))
					names.Add(label);
			}
		}
		if (names.Count == 0) return null;
		return "可用职业：" + string.Join(",", names);
	}

	public static string? GetAttachTypeStr(PvfFile file, PvfGroup pvf)
	{
		if (file.GetAttachType((PvfPack)(object)pvf, out AttachType? at) && at.HasValue)
			return file.ConvertAttachTypeToString(at.Value);
		if (file.GetSectionStringValue("[attach type]", (PvfPack)(object)pvf, out string? raw) && !string.IsNullOrWhiteSpace(raw))
		{
			string trimmed = raw.Trim().ToLowerInvariant();
			if (trimmed == "[avatar trade]") return "装扮可交易";
			if (trimmed.StartsWith("[trade limit]", StringComparison.Ordinal)) return "交易限制";
			if (trimmed == "[sealing not resealing for equip]") return "封装(不可重封)";
			if (trimmed.StartsWith("[account", StringComparison.Ordinal)) return "帐号绑定";
		}
		return null;
	}

	public static string CleanItemName(object? raw)
	{
		string s = StcRenderer.StripMarkup(raw as string);
		if (s.Length == 0) return "";
		s = s.Replace("\\r\\n", " ").Replace("\\n", " ").Replace("\\r", " ")
		     .Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ");
		var sb = new StringBuilder(s.Length);
		bool prevSpace = false;
		foreach (char c in s)
		{
			if (char.IsWhiteSpace(c))
			{
				if (!prevSpace && sb.Length > 0) { sb.Append(' '); prevSpace = true; }
			}
			else
			{
				sb.Append(c);
				prevSpace = false;
			}
		}
		return sb.ToString().Trim();
	}

	public static StackableType? GetStackableType(PvfFile file, PvfGroup pvf)
	{
		if (file.GetStackableType((PvfPack)(object)pvf, out StackableType? st) && st.HasValue)
			return st;
		if (file.GetSectionStringValue("[stackable type]", (PvfPack)(object)pvf, out string? raw) && !string.IsNullOrWhiteSpace(raw))
		{
			if (ModernStackableText.ContainsKey(raw.Trim()))
				return StackableType.材料_无特殊_0;
		}
		return null;
	}

	public static string? GetStackableTypeToGameText(PvfFile file, PvfGroup pvf)
	{
		if (file.GetSectionStringValue("[stackable type]", (PvfPack)(object)pvf, out string? raw) && !string.IsNullOrWhiteSpace(raw))
		{
			if (ModernStackableText.TryGetValue(raw.Trim(), out string? mapped))
				return mapped;
		}
		if (!file.GetStackableType((PvfPack)(object)pvf, out StackableType? st) || !st.HasValue)
			return null;
		int v = (int)st.Value;
		string name = st.Value.ToString();
		if (name.StartsWith("材料_", StringComparison.Ordinal)) return "材料";
		if (name.StartsWith("徽章_", StringComparison.Ordinal)) return "装扮徽章";
		if (name.StartsWith("任务品_", StringComparison.Ordinal)) return "任务";
		if (name.StartsWith("设计图_", StringComparison.Ordinal)) return "设计图";
		if (name.StartsWith("消耗品_", StringComparison.Ordinal)) return "消耗品";
		_ = v;
		return null;
	}

	public static string? JoinBlocks(string? a, string? b)
	{
		var parts = new List<string>(2);
		if (!string.IsNullOrWhiteSpace(a)) parts.Add(a.TrimEnd('\r', '\n'));
		if (!string.IsNullOrWhiteSpace(b))
		{
			string trimmedB = b.TrimEnd('\r', '\n');
			if (parts.Count == 0 || parts[0] != trimmedB)
				parts.Add(trimmedB);
		}
		return parts.Count == 0 ? null : string.Join("\n", parts);
	}

	private static readonly System.Reflection.FieldInfo? EquMasterCodeField =
		typeof(FilePreviewData_Equ).GetField("f1IZ3dRjNB", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

	public static void PostInitEquGroup(FilePreviewData_Equ vm)
	{
		var gt = vm.EquGroupType;
		if (gt == EquGroupType.Children)
		{
			int masterCode = EquMasterCodeField != null ? (int)EquMasterCodeField.GetValue(vm)! : 0;
			if (masterCode <= 0)
			{
				vm.EquGroupType = EquGroupType.None;
				vm.EquGroupName = null!;
				vm.EquGroupItemInfos = null!;
				vm.FullsetBasicExplain = null;
			}
		}
		else if (gt == EquGroupType.Link)
		{
			if (vm.File.GetSectionIntValue("[part set index]", (PvfPack)(object)vm.Pvf, out int psIdx) &&
				psIdx <= 0 &&
				(vm.EquPartsetFile == null || vm.EquPartsetFile.EquItems == null))
			{
				vm.EquGroupType = EquGroupType.None;
				vm.EquPartsetFile = null!;
			}
		}
		else if (gt == EquGroupType.Root)
		{
			if (vm.GroupItemCodeList == null || !vm.GroupItemCodeList.Any(x => x > 0))
			{
				vm.EquGroupType = EquGroupType.None;
				vm.EquGroupName = null!;
				vm.GroupItemCodeList = null!;
				vm.EquGroupItemInfos = null!;
				vm.FullsetBasicExplain = null;
			}
		}
	}

	public static string? EnchantEquipPartsText(List<string>? parts)
	{
		if (parts == null || parts.Count == 0) return null;
		var result = new List<string>();
		foreach (var part in parts)
		{
			if (string.IsNullOrWhiteSpace(part)) continue;
			string trimmed = part.Trim();
			if (PvfFileHelper.StrConvertEquipmentType(trimmed, out EquipmentType? re) && re.HasValue)
			{
				result.Add(re.Value.ToString());
			}
			else if (ModernEquipTypes.TryGetValue(trimmed, out int mVal))
			{
				result.Add(((EquipmentType)mVal).ToString());
			}
			else if (string.Equals(trimmed, "[unlimited challenge]", StringComparison.OrdinalIgnoreCase))
			{
				result.Add("无尽挑战");
			}
			else
			{
				result.Add(trimmed.Trim('[', ']'));
			}
		}
		return result.Count == 0 ? null : string.Join("，", result);
	}

	public static string? EnchantBlueText(ScriptFileParserNew parser, PvfFile file, PvfGroup pvf)
	{
		if (parser?.Sections == null) return null;
		var encSec = parser.Sections.FirstOrDefault(it => it.GetSectionName() == "[enchant]");
		if (encSec == null) return null;
		var parts = new List<string>(3);
		string? w = FormatWhite(parser, encSec.Children, pvf);
		if (!string.IsNullOrWhiteSpace(w)) parts.Add(w);
		string? b = FormatBlue(parser, encSec.Children, pvf);
		if (!string.IsNullOrWhiteSpace(b)) parts.Add(b);
		if (file.GetNameText((PvfPack)(object)pvf, "[stat desc]", out string? name) && !string.IsNullOrWhiteSpace(name))
		{
			string? norm = Entry.Normalize(name)?.Trim('\r', '\n');
			if (!string.IsNullOrWhiteSpace(norm))
				parts.Add(norm);
		}
		return parts.Count == 0 ? null : string.Join("\n", parts);
	}

	public static void ParsePieceSetSkillDataUp(PieceSetAbility psa, PvfSection sec, PvfGroup pvf)
	{
		var items = new List<SkillDataUp>();
		psa.SkillDataUpItems = items;
		if (sec.Children == null) return;
		int end = sec.HasEndSection() ? sec.Children.Count - 1 : sec.Children.Count;
		int count = end - 1;
		if (count <= 0 || count % 7 != 0) return;
		for (int i = 1; i + 6 < end; i += 7)
		{
			var i0 = sec.Children[i].Item;
			var i1 = sec.Children[i + 1].Item;
			var i2 = sec.Children[i + 2].Item;
			var i3 = sec.Children[i + 3].Item;
			var i4 = sec.Children[i + 4].Item;
			var i5 = sec.Children[i + 5].Item;
			var i6 = sec.Children[i + 6].Item;
			if (i0 == null || i1 == null || i2 == null || i3 == null || i4 == null || i5 == null || i6 == null)
				continue;
			if ((int)i0.Type != 7 || (int)i1.Type != 2 || (int)i2.Type != 7 || (int)i3.Type != 7 ||
			    (int)i4.Type != 2 || (int)i5.Type != 7 || (int)i6.Type != 2)
				continue;
			var st = ((PvfPack)pvf).Strtable;
			items.Add(new SkillDataUp
			{
				JobDefaultTypeStr = st.GetStringItem(i0.Data, false),
				JobTypeIndex = i1.Data,
				DungeonType = st.GetStringItem(i2.Data, false),
				SkillStyle = st.GetStringItem(i3.Data, false),
				SkillStyleValue = i4.Data,
				SkillAddType = st.GetStringItem(i5.Data, false),
				SkillAddValue = i6.Data,
			});
		}
	}

	public static string PieceSetText(PieceSetAbility psa)
	{
		var parts = new List<string>(4) { $"[{psa.Number}]套效果" };
		if (!string.IsNullOrWhiteSpace(psa.EquWhiteAttributes))
			parts.Add(psa.EquWhiteAttributes.TrimEnd('\r', '\n'));
		if (!string.IsNullOrWhiteSpace(psa.EquBlueAttributes))
			parts.Add(psa.EquBlueAttributes.TrimEnd('\r', '\n'));
		if (!string.IsNullOrWhiteSpace(psa.parameter_basic_explain))
		{
			string? norm = Entry.Normalize(psa.parameter_basic_explain)?.TrimEnd('\r', '\n');
			if (!string.IsNullOrWhiteSpace(norm))
				parts.Add(norm);
		}
		return string.Join("\n", parts);
	}
}
