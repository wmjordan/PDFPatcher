using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PDFPatcher.Processor.ContentParser;

namespace PDFPatcher.Functions;

[ToolboxItem(true)]
sealed class PdfContentBox : RichTextBox
{
	readonly Timer _timer;
	IntPtr _Handle;
	List<ColorSpan> _spans;
	bool[] _paintedLines;
	int _lineCount;
	int[] _lineStarts = [];
	int _lastFirstVisible = -1,
		_cachedFontHeight = -1,
		_linesPerScreen = -1;
	bool _isColorizing;
	bool _contentSet;
	bool _scrollPending;

	public PdfContentBox() {
		ReadOnly = true;
		DetectUrls = false;

		_timer = new Timer { Interval = 100 };
		_timer.Tick += OnTimerTick;

		VScroll += OnControlVScroll;
		Resize += OnControlResize;
	}

	public bool IsColorizing => _isColorizing;

	/// <summary>文本字符数超过此值时切换到可见区着色模式。</summary>
	public int RtfMaxChars { get; set; } = 512 * 1024;

	/// <summary>文本行数超过此值时切换到可见区着色模式。</summary>
	public int RtfMaxLines { get; set; } = 10000;

	/// <summary>强制使用 RTF 模式（调试用）。</summary>
	public bool ForceRtfMode { get; set; }

	/// <summary>强制使用可见区着色模式（调试用）。</summary>
	public bool ForceColorizeMode { get; set; }

	public void SetContent(
		IEnumerable<ContentState> states,
		RtfColorScheme scheme = null,
		bool formatted = false,
		Func<ContentState, string> commentProvider = null) {
		if (states == null) throw new ArgumentNullException(nameof(states));

		var (text, lineCount, spans) = PdfContentTextBuilder.Build(states, scheme, formatted, commentProvider);

		_timer.Stop();
		_scrollPending = false;
		_isColorizing = true;
		try {
			_spans = null;
			_paintedLines = null;
			_lastFirstVisible = -1;

			bool useRtf = ForceRtfMode || (!ForceColorizeMode
				&& text.Length <= RtfMaxChars
				&& lineCount <= RtfMaxLines);

			if (useRtf) {
				Rtf = PdfContentTextBuilder.BuildRtfFromSpans(text, spans);
				WordWrap = true;
				_contentSet = true;
				return;
			}

			WordWrap = false;
			Text = text;
			_spans = spans;
			_contentSet = true;

			int actualLineCount = text.Length > 0
				? GetLineFromCharIndex(text.Length - 1) + 1
				: 1;
			_paintedLines = new bool[_lineCount = Math.Max(1, actualLineCount)];
		}
		finally {
			_isColorizing = false;
		}

		if (IsHandleCreated)
			BeginInvoke(new Action(OnContentReady));
	}

	void ColorizeVisible() {
		if (_isColorizing
			|| IsDisposed
			|| !IsHandleCreated
			|| _spans == null
			|| _spans.Count == 0
			|| _paintedLines == null
			|| _paintedLines.Length == 0
			|| (Control.MouseButtons & MouseButtons.Left) != 0) return;

		int firstLine = (int)NativeMethods.SendMessage(_Handle, NativeMethods.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
		if (firstLine < 0) firstLine = 0;

		if (_linesPerScreen == -1) {
			UpdateLinesPerScreen();
		}

		int bufFirstLine = Math.Max(0, firstLine - 2);
		int bufLastLine = Math.Min(firstLine + _linesPerScreen + 2, _lineCount);

		bool hasNew = false;
		for (int line = bufFirstLine; line < bufLastLine; line++) {
			if (!_paintedLines[line]) {
				hasNew = true;
				break;
			}
		}
		if (!hasNew) {
			_lastFirstVisible = firstLine;
			return;
		}

		int lineCount = bufLastLine - bufFirstLine + 2;
		if (_lineStarts.Length < lineCount)
			_lineStarts = new int[Math.Max(lineCount, 64)];

		for (int i = 0; i < lineCount; i++) {
			int idx = GetFirstCharIndexFromLine(bufFirstLine + i);
			_lineStarts[i] = idx < 0 ? TextLength : idx;
		}

		int selStart = SelectionStart;
		int selLen = SelectionLength;

		_isColorizing = true;
		NativeMethods.SendMessage(_Handle, NativeMethods.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
		NativeMethods.SendMessage(_Handle, NativeMethods.EM_HIDESELECTION, (IntPtr)1, IntPtr.Zero);
		try {
			for (int i = 0; i < lineCount - 1; i++) {
				int line = bufFirstLine + i;
				if (line >= _lineCount || _paintedLines[line]) continue;

				int lineStart = _lineStarts[i];
				int lineEnd = _lineStarts[i + 1];
				if (lineEnd <= lineStart) {
					_paintedLines[line] = true;
					continue;
				}

				ColorizeRange(lineStart, lineEnd);
				_paintedLines[line] = true;
			}
		}
		finally {
			// HACK: 将选区锚定到可见区内，否则 RichEdit 会连续触发意外的滚动。
			// - 用户光标在可见区：恢复原选区（不滚动）
			// - 用户光标已滚出屏幕：锚定到可见区第一行（不滚动，光标跟随视图）
			int selLine = selStart >= 0 && selStart < TextLength
				? GetLineFromCharIndex(selStart)
				: 0;

			if (selLine >= firstLine && selLine <= firstLine + _linesPerScreen + 1) {
				NativeMethods.SetSelection(_Handle, selStart, selStart + selLen);
			}
			else {
				int anchorChar = _lineStarts[firstLine - bufFirstLine];
				NativeMethods.SetSelection(_Handle, anchorChar, anchorChar);
			}

			NativeMethods.SendMessage(_Handle, NativeMethods.WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
			NativeMethods.SendMessage(_Handle, NativeMethods.EM_HIDESELECTION, IntPtr.Zero, IntPtr.Zero);
			Invalidate();
			_isColorizing = false;
		}

		// 用结束时的实际位置更新，防止 Timer 因残余滚动误触发
		int finalFirst = (int)NativeMethods.SendMessage(_Handle, NativeMethods.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
		_lastFirstVisible = finalFirst >= 0 ? finalFirst : firstLine;
	}

	protected override void OnHandleCreated(EventArgs e) {
		base.OnHandleCreated(e);
		_Handle = Handle;
		NativeMethods.SendMessage(Handle, NativeMethods.EM_SETUNDOLIMIT, IntPtr.Zero, IntPtr.Zero);
		if (_contentSet && _spans != null)
			BeginInvoke(new Action(OnContentReady));
	}

	protected override void OnHandleDestroyed(EventArgs e) {
		base.OnHandleDestroyed(e);
		_Handle = IntPtr.Zero;
	}

	protected override void OnTextChanged(EventArgs e) {
		base.OnTextChanged(e);
		if (!_isColorizing) {
			if (_paintedLines != null)
				Array.Clear(_paintedLines, 0, _paintedLines.Length);
			_lastFirstVisible = -1;
		}
	}

	protected override void OnClientSizeChanged(EventArgs e) {
		base.OnClientSizeChanged(e);
		_linesPerScreen = -1;
	}

	protected override void OnFontChanged(EventArgs e) {
		base.OnFontChanged(e);
		_linesPerScreen = _cachedFontHeight = -1;
	}

	void UpdateLinesPerScreen() {
		if (_cachedFontHeight <= 0)
			_cachedFontHeight = Math.Max(1, Font.Height);
		_linesPerScreen = Math.Max(1, ClientSize.Height / _cachedFontHeight) + 4;
	}

	protected override void WndProc(ref Message m) {
		// 着色期间忽略 RichEdit 内部“滚动到光标”的请求，避免 EM_EXSETSEL 之后的异步滚动
		if (_isColorizing && m.Msg == NativeMethods.EM_SCROLLCARET)
			return;
		base.WndProc(ref m);
	}

	void OnContentReady() {
		if (IsDisposed) return;
		ColorizeVisible();
		if (!IsDisposed) _timer.Start();
	}

	void OnControlVScroll(object sender, EventArgs e) {
		if (_isColorizing) return;
		_scrollPending = true;
	}

	void OnControlResize(object sender, EventArgs e) {
		if (_isColorizing) return;
		_scrollPending = true;
	}

	void OnTimerTick(object sender, EventArgs e) {
		if (_isColorizing || IsDisposed || !IsHandleCreated) return;

		if (_scrollPending) {
			_scrollPending = false;
			ColorizeVisible();
			return;
		}

		int fl = (int)NativeMethods.SendMessage(_Handle, NativeMethods.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
		if (fl < 0) return;
		if (fl != _lastFirstVisible) ColorizeVisible();
	}

	void ColorizeRange(int rangeStart, int rangeEnd) {
		int lo = 0, hi = _spans.Count;
		while (lo < hi) {
			int mid = (lo + hi) >> 1;
			var s = _spans[mid];
			if (s.Start + s.Length <= rangeStart) lo = mid + 1;
			else hi = mid;
		}

		for (int i = lo; i < _spans.Count; i++) {
			var s = _spans[i];
			if (s.Start >= rangeEnd) break;

			int start = Math.Max(s.Start, rangeStart);
			int end = Math.Min(s.Start + s.Length, rangeEnd);
			if (end <= start) continue;

			// 用 EM_EXSETSEL 设置选区，不滚动视图
			NativeMethods.SetSelection(_Handle, start, end);
			SelectionColor = s.PaletteColor.Color;
		}
	}

	protected override void Dispose(bool disposing) {
		if (disposing) {
			_timer.Stop();
			_timer.Dispose();
			VScroll -= OnControlVScroll;
			Resize -= OnControlResize;
		}
		base.Dispose(disposing);
	}

	static class NativeMethods
	{
		public const int WM_SETREDRAW = 0x000B;
		public const int EM_GETFIRSTVISIBLELINE = 0x00CE;
		public const int EM_HIDESELECTION = 0x043F;
		public const int EM_EXSETSEL = 0x0437;
		public const int EM_SCROLLCARET = 0x00B7;
		public const int EM_SETUNDOLIMIT = 0x00D2;

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref CHARRANGE lParam);

		public static void SetSelection(IntPtr hWnd, int start, int end) {
			var range = new CHARRANGE { cpMin = start, cpMax = end };
			SendMessage(hWnd, EM_EXSETSEL, IntPtr.Zero, ref range);
		}

		[StructLayout(LayoutKind.Sequential)]
		struct CHARRANGE
		{
			public int cpMin;
			public int cpMax;
		}
	}
}