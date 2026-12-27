using System;
using System.Collections.Generic;
using CLR;
using MuPDF;
using MuPDF.Extensions;
using PDFPatcher.Common;

namespace PDFPatcher.Processor;

sealed class MuImageExtractor
{
	readonly string _fileMask;
	readonly List<ImageInfo> _images = [];
	readonly ImageExtracterOptions _options;
	readonly HashSet<PdfObject> _dedup = [];
	readonly Stack<PdfObject> _visited = [];

	internal bool PrintImageLocation { get; set; }
	internal List<ImageInfo> Images => _images;

	public MuImageExtractor(ImageExtracterOptions options) {
		_fileMask = String.IsNullOrEmpty(options.FileMask) ? "0" : options.FileMask;
		_options = options;
	}

	/// <summary>提取指定页面的图像信息，保存到 <see cref="Images"/> 集合。</summary>
	/// <param name="document">PDF 文档</param>
	/// <param name="pageNum">页码（从 1 开始）</param>
	internal void ExtractPageImages(Document document, int pageNum) {
		if (pageNum < 1 || pageNum > document.PageCount) {
			return;
		}
		_visited.Clear();
		var o = document.GetPageDictionary(pageNum - 1);
		if (o is null) {
			return;
		}

		// 收集页面字典引用的图片
		PdfDictionary pp;
		if (o.Locate(PdfNames.Resources, PdfNames.XObject).Is(out pp)) {
			ExtractImageInstances(document, pp, ImageSource.Page);
			// 收集页面指令引用的图片


			// 删除页面字典中没有在渲染指令中出现的图片
			if (!_options.ExtractOutOfPageImages) {
			}
		}
		if (o.Locate(PdfNames.Resources, PdfNames.Pattern).Is(out pp)) {
			ExtractImageInstances(document, pp, ImageSource.Pattern);
		}

		// 收集批注中的图片
		if (_options.ExtractAnnotationImages) {
			if (o.GetObject(PdfNames.Annots).Is(out PdfArray an)) {
				foreach (var item in an) {
					ExtractImageInstances(document, item.UnderlyingObject as PdfDictionary, ImageSource.Annotation);
				}
			}
		}
	}

	void ExtractImageInstances(Document document, PdfDictionary container, ImageSource source) {
		if (container == null) {
			return;
		}
		foreach (var item in container) {
			if (PdfNames.SMask.Equals(item.Key)
				|| PdfNames.Mask.Equals(item.Key)
				|| !_options.AllowRedundantImages && _dedup.Contains(item.Value)
				|| item.Value.UnderlyingObject is not PdfDictionary obj
				|| _visited.Contains(item.Value)) {
				continue;
			}
			_visited.Push(item.Value);
			if (!obj.IsStream) {
				goto NEXT;
			}
			var subtype = obj.Get<PdfName>(PdfNames.Subtype);
			if (subtype is null) {
				goto NEXT;
			}
			if (subtype.Equals(PdfNames.Image)) {
				var pdfRef = item.Value as PdfReference;
				if (!_dedup.Add(pdfRef)) {
					goto NEXT;
				}
				using (var img = document.LoadImage(pdfRef)) {
					_images.Add(new ImageInfo(pdfRef, item.Key.Name, img.Width, img.Height, img.CompressedType.ToDescription() + " " + img.Colorspace.Name, source));
				}
				continue;
			}
			else if (subtype.Equals(PdfNames.Form)) {
				if (obj.Locate(PdfNames.Resources, PdfNames.XObject) is PdfDictionary formRes) {
					ExtractImageInstances(document, formRes, source == ImageSource.Page ? ImageSource.Form : source);
				}
			}
		NEXT:
			if (source != ImageSource.Page) {
				ExtractImageInstances(document, obj, source);
			}
			_visited.Pop();
		}
	}

	enum ColorType
	{
		Undefined,
		BlackAndWhite,
		WhiteAndBlack,
		IndexedColor,
		FullColor,
	}

	internal enum ImageSource
	{
		Page,
		Form,
		Annotation,
		Pattern,
		Thumb
	}

	internal sealed record class ImageInfo(PdfReference PdfRef, string Name, int Width, int Height, string Type, ImageSource Source) {
		public string SourceName => Source switch {
			ImageSource.Page => "页面",
			ImageSource.Form => "表单",
			ImageSource.Annotation => "批注",
			ImageSource.Pattern => "填充图案",
			ImageSource.Thumb => "预览图",
			_ => null
		};
	}
}
