using MuPDF;

namespace PDFPatcher.Processor.ContentParser;

sealed class ContentState(GraphicsState graphicsState, Operation operation)
{
	public GraphicsState GraphicsState { get; } = graphicsState;
	public Operation Operation { get; } = operation;

	public string FontName => GraphicsState.CurrentFontName;
	public double FontSize => GraphicsState.FontSize;
	public Matrix TextMatrix => GraphicsState.TextMatrix;
	public Matrix TextLineMatrix => GraphicsState.TextLineMatrix;
	public Matrix Ctm => GraphicsState.Ctm;
	public string Text => GraphicsState.Text;

	public RenderCommandKind CommandKind => Operation.Kind;
	public string Operator => Operation.Info.Name;
}