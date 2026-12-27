using System;
using System.IO;
using System.Text;
using MuPDF;
using MuPDF.Extensions;
using PDFPatcher.Common;
using PDFPatcher.Processor.Imaging;

namespace PDFPatcher.Processor;

internal static class MuPdfHelper
{
	public static string SuggestImageFileExtension(this MuPDF.Image image) {
		return image.CompressedType switch {
			ImageType.Fax or ImageType.JBIG2 or ImageType.TIFF => Constants.FileExtensions.Tif,
			ImageType.JPEG => Constants.FileExtensions.Jpg,
			ImageType.JPX => Constants.FileExtensions.Jp2,
			ImageType.JXR => Constants.FileExtensions.Jpg,
			_ => Constants.FileExtensions.Png,
		};
	}

	public static void Save(this MuPDF.Image image, FilePath filePath) {
		using var pixmap = image.GetPixmap();
		pixmap.Save(filePath);
	}
	public static void Save(this Pixmap pixmap, FilePath filePath) {
		var bmp = pixmap.ToBitmap();
		try {
			bmp.SaveAs(filePath);
		}
		finally {
			bmp.TryDispose();
		}
	}

	internal static Document OpenMuDocument(FilePath sourceFile) {
		if (!sourceFile.ExistsFile) {
			throw new FileNotFoundException("找不到 " + sourceFile, sourceFile);
		}
		var d = Document.Open(sourceFile);
		if (d.NeedsPassword) {
			var authenticated = false;
			if (PdfHelper.PasswordCache.TryGetValue(sourceFile, out byte[] password)) {
				authenticated = d.CheckPassword(password != null ? Encoding.Default.GetString(password) : String.Empty);
			}
			while (!authenticated) {
				using (var f = new PasswordEntryForm(sourceFile)) {
					if (f.ShowDialog() == System.Windows.Forms.DialogResult.Cancel) {
						throw new MuException("密码错误，没有权限打开 PDF 文件。");
					}
					PdfHelper.PasswordCache[sourceFile] = password = Encoding.Default.GetBytes(f.Password);
				}
				authenticated = d.CheckPassword(password != null ? Encoding.Default.GetString(password) : String.Empty);
			}
		}
		return d;
	}
}