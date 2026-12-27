using System;
using System.Collections.Generic;
using System.Windows.Forms;
using BrightIdeasSoftware;
using MuPDF;
using PDFPatcher.Common;
using PDFPatcher.Processor;
using PDFPatcher.Processor.ContentParser;
using PDFPatcher.Processor.Imaging;
using MuRectangle = MuPDF.Box;

namespace PDFPatcher.Functions.Editor;

sealed partial class PagePropertyForm : DraggableForm
{
	static readonly ImageExtracterOptions __Options = new() { ExtractAnnotationImages  = true };
	Document _document;
	bool _opLoaded, _imageLoaded, _keepOnDeactivate;

	public int PageNumber { get; set; }

	public PagePropertyForm() {
		InitializeComponent();
		this.OnFirstLoad(OnLoad);
	}

	void OnLoad() {
		MinimumSize = Size;
		_MainTab.SelectedIndexChanged += UpdatePage;
		_PageDimensionBox.SelectedIndexChanged += _PageDimensionBox_SelectedIndexChanged;
		_CloseButton.Click += (s, args) => Close();
		_FontNameColumn.AsTyped<MuFontAndSize>(f => f.AspectGetter = o => o.FontName);
		_SizeColumn.AsTyped<MuFontAndSize>(f => f.AspectGetter = o => o.Size);
		_TextStyleBox.ScaleColumnWidths();
		Deactivate += CloseOnDeactivate;
	}

	void CloseOnDeactivate(object sender, EventArgs e) {
		if (_keepOnDeactivate) {
			return;
		}
		Deactivate -= CloseOnDeactivate;
		Close();
		Dispose();
	}

	void UpdatePage(object sender, EventArgs e) {
		var t = _MainTab.SelectedTab;
		if (t == _OpPage) {
			if (_opLoaded) { return; }
			using (var p = new Processor.ContentParser.ContentProcessor(_document)) {
				_OpBox.SetContent(p.Process(PageNumber - 1), null, true, s => s.Operation.Kind switch {
					RenderCommandKind.ShowText
						or RenderCommandKind.MoveToNextLineAndShowText
						or RenderCommandKind.NextLineShowText
						or RenderCommandKind.ShowTextWithSpacing => s.Text.Replace("\n", "\\n"),
					RenderCommandKind.SetFont => s.GraphicsState.CurrentFontName,
					_ => null,
				});
			}
			_opLoaded = true;
		}
		else if (t == _ImagesPage) {
			if (_imageLoaded) { return; }

			try {
				InitImagesPage();
			}
			catch (Exception ex) {
				this.ErrorBox("列出图像信息", ex);
			}
			_imageLoaded = true;
		}
	}

	void InitImagesPage() {
		var ex = new MuImageExtractor(__Options);
		ex.ExtractPageImages(_document, PageNumber);
		if (ex.Images.Count != 0) {
			_ImagesBox.ScaleColumnWidths();
			_ImagesBox.UseHyperlinks = true;
			_NameColumn.AsTyped<MuImageExtractor.ImageInfo>(i => i.AspectGetter = info => info.Name);
			_WidthColumn.AsTyped<MuImageExtractor.ImageInfo>(i => i.AspectGetter = info => info.Width.ToText());
			_HeightColumn.AsTyped<MuImageExtractor.ImageInfo>(i => i.AspectGetter = info => info.Height.ToText());
			_CompressedTypeColumn.AsTyped<MuImageExtractor.ImageInfo>(i => i.AspectGetter = info => info.Type);
			_ImageSourceColumn.AsTyped<MuImageExtractor.ImageInfo>(i => i.AspectGetter = info => info.SourceName);
			_ImagesBox.HyperlinkClicked += ImagesBox_HyperlinkClicked;
			_ImagesBox.Objects = ex.Images;
		}
	}

	void ImagesBox_HyperlinkClicked(object sender, HyperlinkClickedEventArgs e) {
		var i = e.Model as MuImageExtractor.ImageInfo;
		_keepOnDeactivate = true;
		try {
			using var img = _document.LoadImage(i.PdfRef);
			var ext = img.SuggestImageFileExtension();
			using var dialog = new SaveFileDialog() {
				FileName = PageNumber + ext,
				Filter = Constants.FileExtensions.ImageFilter,
				AddExtension = true,
				DefaultExt = ext,
				Title = "选择保存文件的位置"
			};
			if (dialog.ShowDialog() == DialogResult.Cancel) {
				return;
			}
			img.Save(dialog.FileName);
		}
		catch (Exception ex) {
			this.ErrorBox("提取图像", ex);
		}
		finally {
			_keepOnDeactivate = false;
		}
	}

	public void LoadPage(Document pdfDocument, Page page) {
		_PageDimensionBox.Items.Clear();
		AddBox(page, page.CropBox, Constants.Content.PageSettings.CropBox);
		AddBox(page, page.MediaBox, Constants.Content.PageSettings.MediaBox);
		AddBox(page, page.TrimBox, Constants.Content.PageSettings.TrimBox);
		AddBox(page, page.ArtBox, Constants.Content.PageSettings.ArtBox);
		AddBox(page, page.BleedBox, Constants.Content.PageSettings.BleedBox);
		_RotationBox.Text = page.Rotation.ToString();
		if (_PageDimensionBox.Items.Count > 0) {
			_PageDimensionBox.SelectedIndex = 0;
		}
		var ts = new HashSet<MuFontAndSize>(new FontAndSizeComparer());
		foreach (var block in page.TextPage) {
			foreach (var line in block) {
				var c = line.FirstCharacter;
				ts.Add(new MuFontAndSize(Model.PdfDocumentFont.RemoveSubsetPrefix(c.Font.Name), c.Size));
			}
		}
		_TextStyleBox.Objects = ts;
		_TextStyleBox.Sort(_SizeColumn, SortOrder.Descending);
		PageNumber = page.PageNumber + 1;
		_document = pdfDocument;
	}

	void AddBox(Page page, MuRectangle rect, string title) {
		if (rect.IsValid && !rect.IsEmpty) {
			_PageDimensionBox.Items.Add(new Box(rect, title));
		}
	}

	void _PageDimensionBox_SelectedIndexChanged(object sender, EventArgs args) {
		if (_PageDimensionBox.SelectedItem is not Box v) {
			return;
		}
		var r = v.Rect;
		_TopBox.Text = r.Bottom.ToText();
		_RightBox.Text = r.Right.ToText();
		_BottomBox.Text = r.Top.ToText();
		_LeftBox.Text = r.Left.ToText();
		_WidthBox.Text = r.Width.ToText();
		_HeightBox.Text = r.Height.ToText();
	}

	sealed class Box(MuRectangle rect, string title)
	{
		public readonly MuRectangle Rect = rect;
		public readonly string Title = title;

		public override string ToString() {
			return Title;
		}
	}

	sealed class MuFontAndSize(string fontName, float size)
	{
		public readonly string FontName = fontName;
		public readonly float Size = size;
	}

	sealed class FontAndSizeComparer : IEqualityComparer<MuFontAndSize>
	{
		public bool Equals(MuFontAndSize x, MuFontAndSize y) {
			return x.FontName == y.FontName && x.Size == y.Size;
		}

		public int GetHashCode(MuFontAndSize obj) {
			return obj.FontName.GetHashCode() ^ obj.Size.GetHashCode();
		}
	}
}
