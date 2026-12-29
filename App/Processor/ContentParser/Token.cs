using System;
using System.Collections.Generic;
using System.Text;
using MuPDF;
using PDFPatcher.Common;

namespace PDFPatcher.Processor.ContentParser;

/// <summary>
/// PDF Token 对象，包含原始引用和解析后的值
/// </summary>
sealed class Token(byte[] buffer, int offset, int length, TokenType type, object value)
{
	public static readonly Token[] EmptyTokens = [];
	public static readonly Token Null = new(TokenType.Null, null);
	public static readonly Token True = new(TokenType.Boolean, true);
	public static readonly Token False = new(TokenType.Boolean, false);

	// 静态工厂方法
	public static Token Boolean(bool value) => new(TokenType.Boolean, value);
	public static Token Integer(long value) => new(TokenType.Integer, value);
	public static Token Real(double value) => new(TokenType.Real, value);
	public static Token String(string value) => new(TokenType.String, value);
	public static Token HexString(string value) => new(TokenType.HexString, value);
	public static Token Name(string value) => new(TokenType.Name, value);
	public static Token Keyword(string value) => new(TokenType.Keyword, value);
	public static Token Array(List<Token> value) => new(TokenType.Array, value);
	public static Token Dictionary(Dictionary<string, Token> value) => new(TokenType.Dictionary, value);
	public static Token InlineImage(InlineImageContent value) => new(TokenType.InlineImage, value);

	internal readonly byte[] Buffer = buffer; // 保留对原始字节数组的引用
	internal readonly int Offset = offset;    // 起始偏移量
	internal readonly int Length = length;    // 长度

	public TokenType Type { get; } = type;
	public object Value { get; } = value;

	public Token(TokenType type, object value) : this(null, 0, 0, type, value) { }

	public static implicit operator Token(bool value) => Boolean(value);
	public static implicit operator Token(long value) => Integer(value);
	public static implicit operator Token(double value) => Real(value);
	public static implicit operator Token(string value) => String(value); // 默认作为括号字符串

	/// <summary>
	/// 获取原始字符串表示（用于还原 PDF 内容）
	/// </summary>
	public string GetRawString() {
		if (Buffer == null) {
			throw new InvalidOperationException("此 Token 没有原始字节引用，无法获取原始字符串。");
		}
		// 使用 Latin-1 (ISO-8859-1) 编码，确保字节 0-255 与字符一一对应，不发生转换
		return Encoding.GetEncoding("Latin1").GetString(Buffer, Offset, Length);
	}

	public List<Token> AsArray() {
		return Type == TokenType.Array ? (List<Token>)Value : null;
	}
	public Dictionary<string, Token> AsDictionary() {
		return Type == TokenType.Dictionary ? (Dictionary<string, Token>)Value : null;
	}
	public long AsInt64() {
		return Type switch {
			TokenType.Integer => (long)Value,
			TokenType.Real => ((double)Value).ToInt64(),
			_ => 0,
		};
	}
	public long AsInt64(long defaultValue) {
		return Type switch {
			TokenType.Integer => (long)Value,
			TokenType.Real => ((double)Value).ToInt64(),
			_ => defaultValue,
		};
	}
	public float AsFloat() {
		return Type switch {
			TokenType.Integer => (long)Value,
			TokenType.Real => (float)(double)Value,
			_ => 0,
		};
	}
	public float AsFloat(float defaultValue) {
		return Type switch {
			TokenType.Integer => (long)Value,
			TokenType.Real => (float)(double)Value,
			_ => defaultValue,
		};
	}
	public double AsDouble() {
		return Type switch {
			TokenType.Integer => (long)Value,
			TokenType.Real => (double)Value,
			_ => 0,
		};
	}
	public double AsDouble(double defaultValue) {
		return Type switch {
			TokenType.Integer => (long)Value,
			TokenType.Real => (double)Value,
			_ => defaultValue,
		};
	}
	public string AsString() {
		return Type switch {
			TokenType.String
			or TokenType.Name => (string)Value,
			TokenType.HexString => PdfHexDecoder.Decode((string)Value),
			_ => null
		};
	}

	public string AsString(string defaultValue) {
		return Type switch {
			TokenType.String
			or TokenType.Name => (string)Value,
			_ => defaultValue
		};
	}

	public override string ToString() {
		return Type switch {
			TokenType.Null => "null",
			TokenType.Boolean
				or TokenType.Integer
				or TokenType.Real
				or TokenType.Keyword
				or TokenType.String
				or TokenType.HexString
				or TokenType.Name // // 对于名称对象，原始字节中已经包含了前导斜杠 /
				=> GetRawString(),
			TokenType.Array => GetArrayString(),// 数组：递归处理
			TokenType.Dictionary => GetDictionaryString(),// 字典：递归处理
			TokenType.InlineImage => GetInlineImageString(),// 内联图像：详细输出其字典内容和二进制数据长度
			_ => GetRawString(),// 默认回退：输出原始字节
		};
	}

	string GetArrayString() {
		if (Value is List<Token> list) {
			var sb = new StringBuilder("[", 32);
			bool hasItem = false;
			foreach (var item in list) {
				if (hasItem) {
					sb.Append(' ');
				}
				else {
					hasItem = true;
				}
				sb.Append(item.ToString());
			}
			return sb.Append(']').ToString();
		}
		return "[Array Error]";
	}

	string GetDictionaryString() {
		if (Value is Dictionary<string, Token> dict) {
			var sb = new StringBuilder("<<", 32);
			foreach (var kvp in dict) {
				if (sb.Length > 2) {
					sb.Append(' ');
				}
				// 1. 输出 Key：手动补上斜杠，然后输出名称字符串
				// 2. 输出 Value：递归调用
				sb.Append('/')
					.Append(kvp.Key)
					.Append(' ')
					.Append(kvp.Value.ToString());
			}
			return sb.Append('>').Append('>').ToString();
		}
		return "<</Dictionary Error>>";
	}

	string GetInlineImageString() {
		if (Value is InlineImageContent img) {
			var sb = new StringBuilder("<< ", 32);
			// 遍历内联图像的字典参数
			foreach (var kvp in img.Dictionary) {
				sb.Append('/');
				sb.Append(kvp.Key);
				sb.Append(' ');
				sb.Append(kvp.Value.ToString());
				sb.Append(' ');
			}
			// 输出数据摘要
			return sb.Append(">> [Binary Data ")
				.Append(img.Data.Length)
				.Append(" bytes]")
				.ToString();
		}
		return "[Inline Image Error]";
	}

	static class PdfHexDecoder
	{
		static readonly sbyte[] HexLookup = BuildHexLookup();
		static readonly string[] PdfDocEncodingMap = BuildPdfDocEncodingMap();

		static sbyte[] BuildHexLookup() {
			var t = new sbyte[256];
			for (int i = 0; i < 256; i++) t[i] = -1;
			for (char c = '0'; c <= '9'; c++) t[c] = (sbyte)(c - '0');
			for (char c = 'a'; c <= 'f'; c++) t[c] = (sbyte)(c - 'a' + 10);
			for (char c = 'A'; c <= 'F'; c++) t[c] = (sbyte)(c - 'A' + 10);
			return t;
		}

		/// <summary>
		/// 解码 PDF 十六进制文本字符串（如 "&lt;FEFF6C11&gt;" 或 "FEFF6C11"）为 Unicode 字符串。
		/// </summary>
		public static string Decode(string hex) {
			return string.IsNullOrEmpty(hex) ? string.Empty : DecodeBytes(HexToBytes(hex));
		}

		public static byte[] HexToBytes(string hex) {
			if (string.IsNullOrEmpty(hex)) return [];

			// 阶段 A：清理 —— 用栈上 Span 避免中间字符串分配
			int maxBytes = (hex.Length + 1) / 2;
	#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
			Span<char> buffer = maxBytes * 2 <= 512
				? stackalloc char[maxBytes * 2]
				: new char[maxBytes * 2];
	#else
			char[] buffer = new char[maxBytes * 2];
	#endif
			int len = 0;
			for (int i = 0; i < hex.Length; i++) {
				char c = hex[i];
				if (c == '<' || c == '>' || char.IsWhiteSpace(c)) continue;
				if (len < buffer.Length) buffer[len++] = c;
			}
			if (len == 0) return [];
			if ((len & 1) == 1) buffer[len++] = '0'; // 奇数补 0

			// 阶段 B：转换
	#if NET5_0_OR_GREATER
			// .NET 5+ 内置实现，SIMD 加速，最快
			return Convert.FromHexString(buffer.Slice(0, len).ToString());
	#else
			// 查表法，零 Substring 分配
			byte[] bytes = new byte[len / 2];
			for (int i = 0, j = 0; i < len; i += 2, j++) {
				int hi = HexLookup[buffer[i]];
				int lo = HexLookup[buffer[i + 1]];
				if (hi < 0 || lo < 0)
					throw new FormatException($"非法十六进制字符: '{buffer[i]}' / '{buffer[i + 1]}'");
				bytes[j] = (byte)((hi << 4) | lo);
			}
			return bytes;
	#endif
		}

		/// <summary>
		/// 按 PDF 文本字符串规则（BOM 检测）解码字节序列。
		/// </summary>
		public static string DecodeBytes(byte[] bytes) {
			if (bytes == null || bytes.Length == 0) return string.Empty;

			// UTF-16BE BOM: FE FF
			if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) {
				int len = bytes.Length - 2;
				if ((len & 1) == 1) len--; // 丢弃孤立尾字节
				return Encoding.BigEndianUnicode.GetString(bytes, 2, len);
			}

			// UTF-8 BOM: EF BB BF (PDF 2.0+)
			if (bytes.Length >= 3 &&
				bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) {
				return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
			}

			// 无 BOM：PDFDocEncoding
			return DecodePdfDocEncoding(bytes);
		}

		private static string DecodePdfDocEncoding(byte[] bytes) {
			// 省略：与上一版相同的查表逻辑
			// 这里直接使用 StringBuilder 预分配容量
			var sb = new StringBuilder(bytes.Length);
			foreach (byte b in bytes) {
				string ch = PdfDocEncodingMap[b];
				if (ch != null) sb.Append(ch);
			}
			return sb.ToString();
		}

		static string[] BuildPdfDocEncodingMap() {
			// 默认：按 Latin-1 填充
			var map = new string[256];
			for (int i = 0; i < 256; i++)
				map[i] = ((char)i).ToString();

			// 0x00–0x17 未定义（保留 Latin-1 亦可，本实现保持原字节）
			for (int i = 0x00; i <= 0x17; i++) map[i] = null;

			// 0x18–0x1F：重音/修饰符号
			map[0x18] = "\u02D8"; // ˘ BREVE
			map[0x19] = "\u02C7"; // ˇ CARON
			map[0x1A] = "\u02C6"; // ˆ MODIFIER LETTER CIRCUMFLEX ACCENT
			map[0x1B] = "\u02D9"; // ˙ DOT ABOVE
			map[0x1C] = "\u02DD"; // ˝ DOUBLE ACUTE ACCENT
			map[0x1D] = "\u02DB"; // ˛ OGONEK
			map[0x1E] = "\u02DA"; // ˚ RING ABOVE
			map[0x1F] = "\u02DC"; // ˜ SMALL TILDE

			// 0x7F 未定义
			map[0x7F] = null;

			// 0x80–0x9E：与 Latin-1 不同
			map[0x80] = "\u2022"; // • BULLET
			map[0x81] = "\u2020"; // † DAGGER
			map[0x82] = "\u2021"; // ‡ DOUBLE DAGGER
			map[0x83] = "\u2026"; // … HORIZONTAL ELLIPSIS
			map[0x84] = "\u2014"; // — EM DASH
			map[0x85] = "\u2013"; // – EN DASH
			map[0x86] = "\u0192"; // ƒ FLORIN
			map[0x87] = "\u2044"; // ⁄ FRACTION SLASH
			map[0x88] = "\u2039"; // ‹ SINGLE LEFT ANGLE QUOTE
			map[0x89] = "\u203A"; // › SINGLE RIGHT ANGLE QUOTE
			map[0x8A] = "\u2212"; // − MINUS SIGN
			map[0x8B] = "\u2030"; // ‰ PER MILLE
			map[0x8C] = "\u201E"; // „ DOUBLE LOW-9 QUOTE
			map[0x8D] = "\u201C"; // “ LEFT DOUBLE QUOTE
			map[0x8E] = "\u201D"; // ” RIGHT DOUBLE QUOTE
			map[0x8F] = "\u2018"; // ‘ LEFT SINGLE QUOTE
			map[0x90] = "\u2019"; // ’ RIGHT SINGLE QUOTE
			map[0x91] = "\u201A"; // ‚ SINGLE LOW-9 QUOTE
			map[0x92] = "\u2122"; // ™ TRADE MARK
			map[0x93] = "\uFB01"; // ﬁ FI LIGATURE
			map[0x94] = "\uFB02"; // ﬂ FL LIGATURE
			map[0x95] = "\u0141"; // Ł L WITH STROKE
			map[0x96] = "\u0152"; // Œ OE CAPITAL
			map[0x97] = "\u0160"; // Š S WITH CARON
			map[0x98] = "\u0178"; // Ÿ Y WITH DIAERESIS
			map[0x99] = "\u017D"; // Ž Z WITH CARON
			map[0x9A] = "\u0131"; // ı DOTLESS I
			map[0x9B] = "\u0142"; // ł L WITH STROKE
			map[0x9C] = "\u0153"; // œ OE SMALL
			map[0x9D] = "\u0161"; // š s WITH CARON
			map[0x9E] = "\u017E"; // ž z WITH CARON
			map[0x9F] = null;     // 未定义

			// 0xA0 是 €（与 Latin-1 的 NBSP 不同）
			map[0xA0] = "\u20AC";

			// 0xAD 未定义（Latin-1 的 SOFT HYPHEN 在 PDFDocEncoding 中未定义）
			map[0xAD] = null;

			return map;
		}
	}
}
