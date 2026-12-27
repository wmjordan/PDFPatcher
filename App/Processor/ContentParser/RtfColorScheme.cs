using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace PDFPatcher.Processor.ContentParser;

/// <summary>
/// RTF 着色方案。可修改各 TokenType / OperatorCategory 对应的颜色。
/// </summary>
sealed class RtfColorScheme
{
	public Color DefaultColor { get; set; } = Color.Black;
	public Color CommentColor { get; set; } = Color.Green;
	public Color OperatorColor { get; set; } = Color.Blue;

	public Dictionary<TokenType, Color> TokenColors { get; } = new();
	public Dictionary<OperatorCategory, Color> OperatorCategoryColors { get; } = new();

	public RtfColorScheme() {
		TokenColors[TokenType.Null] = Color.Gray;
		TokenColors[TokenType.Boolean] = Color.Blue;
		TokenColors[TokenType.Integer] = Color.Black;
		TokenColors[TokenType.Real] = Color.Black;
		TokenColors[TokenType.String] = Color.DarkViolet;
		TokenColors[TokenType.HexString] = Color.DarkViolet;
		TokenColors[TokenType.Name] = Color.Purple;
		TokenColors[TokenType.Keyword] = Color.Blue;
		TokenColors[TokenType.Array] = Color.Black;
		TokenColors[TokenType.Dictionary] = Color.Black;
		TokenColors[TokenType.InlineImage] = Color.Gray;

		OperatorCategoryColors[OperatorCategory.Text] = Color.Blue;
		OperatorCategoryColors[OperatorCategory.GraphicsState] = Color.Teal;
		OperatorCategoryColors[OperatorCategory.Color] = Color.Orange;
		OperatorCategoryColors[OperatorCategory.Path] = Color.Brown;
		OperatorCategoryColors[OperatorCategory.Painting] = Color.DarkGoldenrod;
		OperatorCategoryColors[OperatorCategory.MarkedContent] = Color.Purple;
		OperatorCategoryColors[OperatorCategory.Compatibility] = Color.Gray;
		OperatorCategoryColors[OperatorCategory.Image] = Color.Gray;
		OperatorCategoryColors[OperatorCategory.XObject] = Color.DarkGreen;
		OperatorCategoryColors[OperatorCategory.Unknown] = Color.Red;
	}

	public Color GetTokenColor(TokenType type) {
		return TokenColors.TryGetValue(type, out var c) ? c : DefaultColor;
	}

	public Color GetOperatorColor(OperatorCategory category) {
		return OperatorCategoryColors.TryGetValue(category, out var c) ? c : OperatorColor;
	}
}
