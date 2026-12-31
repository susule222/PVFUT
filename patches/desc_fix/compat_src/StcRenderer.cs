using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PvfCode.Services.PreviewPvfFileFolder;

namespace PvfUtility.Equipment115;

public static class StcRenderer
{
	public record Segment(string Text, string? Colour);

	private static readonly Regex Tags = new Regex("<(?:monster::[^>]+|(?:stc|tst):{1,2}([A-Za-z0-9_]+)(?::{1,2}[A-Za-z0-9_]+)*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

	public static IReadOnlyList<Segment> Parse(string? input)
	{
		string text = Entry.Normalize(input) ?? "";
		List<Segment> list = new List<Segment>();
		string? colour = null;
		int num = 0;
		foreach (Match item in Tags.Matches(text))
		{
			if (item.Index > num)
			{
				list.Add(new Segment(text.Substring(num, item.Index - num), colour));
			}
			if (item.Groups[1].Success)
			{
				string text2 = item.Groups[1].Value.ToLowerInvariant();
				colour = ((text2 == "default") ? null : text2);
			}
			num = item.Index + item.Length;
		}
		if (num < text.Length)
		{
			list.Add(new Segment(text.Substring(num), colour));
		}
		return list;
	}

	public static string StripMarkup(string? input)
	{
		if (string.IsNullOrEmpty(input))
		{
			return "";
		}
		return Tags.Replace(input, "");
	}

	public static string Render(TextBlock target, string? value)
	{
		IReadOnlyList<Segment> readOnlyList = Parse(value);
		IReadOnlyDictionary<string, Brush> readOnlyDictionary = StcPalette.Get(target.DataContext as FilePreviewDataBase);
		target.Inlines.Clear();
		foreach (Segment item in readOnlyList)
		{
			Run run = new Run(item.Text);
			if (item.Colour != null && readOnlyDictionary.TryGetValue(item.Colour, out var value2))
			{
				run.Foreground = value2;
			}
			target.Inlines.Add(run);
		}
		return string.Concat(readOnlyList.Select((Segment p) => p.Text));
	}
}
