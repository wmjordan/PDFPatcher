using System;
using iTextSharp.text.pdf.parser;

namespace PDFPatcher.Model;

sealed class GraphicsState
{
	public Matrix TransMatrix { get; set; } = new Matrix();
	public float CharacterSpacing { get; set; }
	public float WordSpacing { get; set; }
	public float HorizontalScaling { get; set; } = 1.0f;
	public float Leading { get; set; }
	public int FontID { get; set; }
	public FontInfo Font { get; set; }
	public float FontSize { get; set; }
	public int RenderMode { get; set; }
	public float Rise { get; set; }
	public bool KnockOut { get; set; } = true;

	public GraphicsState Copy() {
		return MemberwiseClone() as GraphicsState;
	}
}
