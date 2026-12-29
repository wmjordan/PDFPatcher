using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using PDFPatcher.Common;

namespace PDFPatcher.Processor.ContentParser;

internal static class PdfContentTextBuilder
{
	const string HexDigits = "0123456789ABCDEF";

	static readonly TokenType[] s_tokenTypes = (TokenType[])Enum.GetValues(typeof(TokenType));
	static readonly OperatorCategory[] s_categories = (OperatorCategory[])Enum.GetValues(typeof(OperatorCategory));

	/// <summary>
	/// 将 ContentState 序列编译为纯文本和对应的颜色区间。
	/// 偏移量为纯文本中的字符偏移（string 的字符索引），不是字节偏移。
	/// 空白字符不单独着色：它们被吸收进前一个 span（继承前一个 span 的颜色）。
	/// </summary>
	public static TextWithColorSpans Build(
		IEnumerable<ContentState> states,
		RtfColorScheme scheme = null,
		bool formatted = false,
		Func<ContentState, string> commentProvider = null) {
		scheme ??= new RtfColorScheme();
		commentProvider ??= DefaultCommentProvider;
		var palette = new Palette();

		// 在循环外缓存颜色 → PaletteIndex 映射，避免热路径中的 Dictionary 查找
		var tokenColors = new PaletteIndex[s_tokenTypes.Length];
		for (int i = 0; i < s_tokenTypes.Length; i++) {
			TokenType type = s_tokenTypes[i];
			var c = scheme.GetTokenColor(type);
			tokenColors[(int)type] = new PaletteIndex(palette, palette.Add(c));
		}
		var categoryColors = new PaletteIndex[s_categories.Length];
		for (int i = 0; i < s_categories.Length; i++) {
			OperatorCategory category = s_categories[i];
			var c = scheme.GetOperatorColor(category);
			categoryColors[(int)category] = new PaletteIndex(palette, palette.Add(c));
		}
		var commentColor = new PaletteIndex(palette, palette.Add(scheme.CommentColor));
		// 内联图像细分着色所需的固定颜色
		var nameColor = tokenColors[(int)TokenType.Name];
		var idColor = categoryColors[(int)OperatorCategory.Image];
		var imageColor = tokenColors[(int)TokenType.InlineImage];

		var sb = new StringBuilder(1024);
		var spans = new List<ColorSpan>(32);
		int lineCount = 0;
		int indent = 0;
		bool firstLine = true;

		// 空白处理：扩展前一个 span（继承前一个颜色）；若无前一个 span，忽略
		void ExtendLastSpan(int start, int length) {
			if (spans.Count == 0) return;
			var last = spans[spans.Count - 1];
			if (last.Start + last.Length == start)
				spans[spans.Count - 1] = new ColorSpan(last.Start, last.Length + length, last.PaletteColor);
		}

		void AppendSpan(int start, int length, PaletteIndex color) {
			if (spans.Count > 0) {
				var last = spans[spans.Count - 1];
				if (last.PaletteColor == color && last.Start + last.Length == start) {
					spans[spans.Count - 1] = new ColorSpan(last.Start, last.Length + length, color);
					return;
				}
			}
			spans.Add(new ColorSpan(start, length, color));
		}

		// 非空白内容：创建或扩展 span
		void Emit(string text, PaletteIndex color) {
			if (string.IsNullOrEmpty(text)) return;
			int start = sb.Length;
			sb.Append(text);
			AppendSpan(start, text.Length, color);
		}

		// 空白：继承前一个 span 的颜色，不创建新 span
		void EmitWhitespace(string text) {
			if (string.IsNullOrEmpty(text)) return;
			int start = sb.Length;
			sb.Append(text);
			ExtendLastSpan(start, text.Length);
		}

		// 连续空格（缩进）：直接 Append，无临时字符串
		void EmitSpaces(int count) {
			if (count <= 0) return;
			int start = sb.Length;
			sb.Append(' ', count);
			ExtendLastSpan(start, count);
		}

		void EmitToken(Token token) {
			if (token.Type == TokenType.InlineImage && token.Value is InlineImageContent img) {
				EmitInlineImage(img);
				return;
			}
			int start = sb.Length;
			WriteTokenText(sb, token);
			int len = sb.Length - start;
			if (len > 0) AppendSpan(start, len, tokenColors[(int)token.Type]);
		}

		void EmitNewLine() {
			EmitWhitespace("\n");
			++lineCount;
		}
		void EmitNewLineAndIndent() {
			EmitWhitespace("\n");
			++lineCount;
			if (indent > 0) EmitSpaces(indent * 2);
		}

		void EmitInlineImage(InlineImageContent img) {
			// 字典键值对：/Key Value /Key Value，最后一项后无尾随空格
			var dict = img.Dictionary;
			if (dict.Count > 0) {
				bool first = true;
				foreach (var kv in dict) {
					if (!first) EmitWhitespace(" ");
					first = false;

					int keyStart = sb.Length;
					sb.Append('/').Append(kv.Key);
					AppendSpan(keyStart, sb.Length - keyStart, nameColor);

					EmitWhitespace(" ");
					EmitToken(kv.Value);
				}
				// 字典结束，换行缩进后输出 ID
				EmitNewLineAndIndent();
			}

			// ID 独立一行
			int idStart = sb.Length;
			sb.Append("ID");
			AppendSpan(idStart, 2, idColor);
			EmitNewLineAndIndent();

			// HexBin 数据
			ByteSegment data = img.Data;
			int take = Math.Min(data.Length, 100);
			if (take == 100 && data.Length < 129) {
				take = data.Length;
			}
			if (take > 0) {
				int dataStart = sb.Length;
				WriteHexData(sb, data, take);
				AppendSpan(dataStart, sb.Length - dataStart, imageColor);

				if (data.Length > take) {
					Emit(" % 共 " + data.Length + " 字节", commentColor);
				}
				EmitNewLineAndIndent();
			}
		}

		foreach (var state in states) {
			var op = state.Operation;
			var info = op.Info;
			var opColor = categoryColors[(int)info.Category];

			if (formatted) {
				if (info.IsEndScope) indent = Math.Max(0, indent - 1);
				if (!firstLine) {
					++lineCount;
					EmitWhitespace("\n");
				}
				firstLine = false;
				if (indent > 0) EmitSpaces(indent * 2);

				for (int i = 0; i < op.Operands.Length; i++) {
					if (i > 0) EmitWhitespace(" ");
					EmitToken(op.Operands[i]);
				}
				// 操作数已以空白字符结尾时不再补分隔空格，避免 EI 前出现多余空格
				if (op.Operands.Length > 0 && sb.Length > 0) {
					char last = sb[sb.Length - 1];
					if (last != '\n' && last != ' ') {
						EmitWhitespace(" ");
					}
				}
				Emit(op.Operator, opColor);

				if (commentProvider != null) {
					string comment = commentProvider(state);
					if (!string.IsNullOrEmpty(comment)) {
						Emit(" % ", commentColor);
						Emit(comment, commentColor);
					}
				}

				if (info.IsBeginScope) indent++;
			}
			else {
				for (int i = 0; i < op.Operands.Length; i++) {
					EmitToken(op.Operands[i]);
					EmitWhitespace(" ");
				}
				Emit(op.Operator, opColor);
				EmitWhitespace(" ");
			}
		}

		return new(sb.ToString(), lineCount, spans);
	}

	/// <summary>
	/// 从纯文本 + 颜色区间直接构建 RTF。
	/// 颜色表来自 span 引用的调色板（只包含实际用到的颜色），
	/// RTF 颜色引用直接取调色板缓存的字符串（O(1)）。
	/// </summary>
	public static string BuildRtfFromSpans(string text, List<ColorSpan> spans) {
		if (spans == null || spans.Count == 0) return string.Empty;

		var palette = spans[0].PaletteColor.Palette;
		if (palette == null) return string.Empty;

		var sb = new StringBuilder(text.Length * 2 + 512);
		sb.Append(@"{\rtf1\ansi\ansicpg936\deff0");
		palette.AppendColorTable(sb);

		int lastRtfRefIdx = -1;
		int pos = 0;

		for (int i = 0; i < spans.Count; i++) {
			var s = spans[i];
			if (s.Start > pos) {
				// 间隙（理论上不存在，Build 已保证连续覆盖）：开头用第一个 span 的颜色，
				// 否则保持前一个颜色。
				if (lastRtfRefIdx < 0) {
					sb.Append(palette.GetRtfRef(s.PaletteColor.Index));
					lastRtfRefIdx = s.PaletteColor.Index;
				}
				AppendEscapedRtf(sb, text, pos, s.Start - pos);
			}

			int rtfRefIdx = s.PaletteColor.Index;
			if (rtfRefIdx != lastRtfRefIdx) {
				sb.Append(palette.GetRtfRef(rtfRefIdx));
				lastRtfRefIdx = rtfRefIdx;
			}
			AppendEscapedRtf(sb, text, s.Start, s.Length);
			pos = s.Start + s.Length;
		}

		if (pos < text.Length) {
			AppendEscapedRtf(sb, text, pos, text.Length - pos);
		}

		sb.Append('}');
		return sb.ToString();
	}

	static void WriteTokenText(StringBuilder sb, Token token) {
		var buffer = token.Buffer;
		if (buffer != null) {
			int offset = token.Offset;
			int length = token.Length;
			for (int i = 0; i < length; i++) {
				sb.Append((char)buffer[offset + i]);
			}
			return;
		}

		sb.Append(token.ToString());
	}

	static void WriteHexData(StringBuilder sb, ByteSegment data, int count) {
		for (int i = 0; i < count; i++) {
			if (i > 0) sb.Append(' ');
			byte b = data.Buffer[data.Offset + i];
			sb.Append(HexDigits[b >> 4]).Append(HexDigits[b & 0xF]);
		}
	}

	static void WriteHexBin(StringBuilder sb, ByteSegment data) {
		int take = Math.Min(data.Length, 100);
		if (take == 100 && data.Length < 129) {
			take = data.Length;
		}
		for (int i = 0; i < take; i++) {
			if (i > 0) sb.Append(' ');
			byte b = data.Buffer[data.Offset + i];
			sb.Append(HexDigits[b >> 4]).Append(HexDigits[b & 0xF]);
		}
		if (data.Length > take) {
			sb.Append(" % 忽略剩余 ").Append(data.Length - take).Append(" 字节");
		}
	}

	static void AppendEscapedRtf(StringBuilder sb, string text, int start, int length) {
		int end = start + length;
		for (int i = start; i < end; i++) {
			char ch = text[i];
			if (ch == '\\' || ch == '{' || ch == '}') { sb.Append('\\').Append(ch); continue; }
			if (ch == '\r') {
				if (i + 1 < end && text[i + 1] == '\n') i++;
				sb.Append(@"\par ");
				continue;
			}
			if (ch == '\n') { sb.Append(@"\par "); continue; }
			if (ch == '\t') { sb.Append(' '); continue; }
			if (ch >= 0x20 && ch <= 0x7E) { sb.Append(ch); continue; }
			sb.Append(@"\u").Append((short)ch).Append('?');
		}
	}

	static string DefaultCommentProvider(ContentState s) {
		return s.Operation.Kind switch {
			RenderCommandKind.ShowText
				or RenderCommandKind.MoveToNextLineAndShowText
				or RenderCommandKind.NextLineShowText
				or RenderCommandKind.ShowTextWithSpacing => s.Text.Replace("\n", "\\n"),
			RenderCommandKind.BeginMarkedContentWithProps => s.Text?.Replace("\n", "\\n"),
			RenderCommandKind.SetFont => s.GraphicsState.CurrentFontName,
			_ => null,
		};
	}
}
/// <summary>
/// 调色板：缓存所有不重复颜色及其 RTF 引用形式（\cfN ）。
/// </summary>
internal sealed class Palette
{
	readonly List<Color> _colors = new();
	readonly List<string> _rtfRefs = new();
	readonly Dictionary<Color, int> _indexMap = new();

	/// <summary>获取颜色索引（从 0 开始），如不存在则添加。</summary>
	public int Add(Color color) {
		if (_indexMap.TryGetValue(color, out int idx)) return idx;
		idx = _colors.Count;
		_colors.Add(color);
		_indexMap[color] = idx;
		// RTF 颜色表 1-based：\cf(idx + 1)
		_rtfRefs.Add(@"\cf" + (idx + 1).ToText() + " ");
		return idx;
	}

	public Color GetColor(int index) => _colors[index];
	public string GetRtfRef(int index) => _rtfRefs[index];
	public int Count => _colors.Count;

	/// <summary>将颜色表（\colortbl）写入 RTF 头部。</summary>
	public void AppendColorTable(StringBuilder sb) {
		sb.Append(@"{\colortbl;");
		for (int i = 0; i < _colors.Count; i++) {
			var c = _colors[i];
			sb.Append(@"\red").Append(c.R)
			  .Append(@"\green").Append(c.G)
			  .Append(@"\blue").Append(c.B)
			  .Append(';');
		}
		sb.Append('}');
	}
}

/// <summary>调色板引用：调色板 + 索引。</summary>
internal readonly record struct PaletteIndex(Palette Palette, int Index)
{
	public Color Color => Palette.GetColor(Index);
}

/// <summary>颜色区间，Start/Length 为纯文本中的字符偏移。</summary>
internal readonly record struct ColorSpan(int Start, int Length, PaletteIndex PaletteColor);

readonly record struct TextWithColorSpans(string Text, int LineCount, List<ColorSpan> Spans);
