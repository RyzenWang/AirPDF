using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using AirPdf.Core.Models;

namespace AirPdf.App.Services;

/// <summary>
/// Lightweight runtime localization. Static XAML text uses DynamicResource keys
/// such as <c>L.Open</c>; code-generated text goes through <see cref="T"/> and
/// <see cref="Format"/>.
/// </summary>
public sealed class LocalizationService : IDisposable
{
    public const string English = "en";
    public const string ChineseSimplified = "zh-CN";

    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Catalog =
        new Dictionary<string, (string En, string Zh)>(StringComparer.Ordinal)
        {
            ["L.Open"] = ("Open", "打开"),
            ["L.OpenPdf"] = ("Open a PDF", "打开 PDF"),
            ["L.OpenTooltip"] = ("Open a PDF (Ctrl+O)", "打开 PDF（Ctrl+O）"),
            ["L.Home"] = ("Home", "主页"),
            ["L.HomeTooltip"] = ("Back to home", "回到主页"),
            ["L.PreviousPage"] = ("Previous page", "上一页"),
            ["L.NextPage"] = ("Next page", "下一页"),
            ["L.ZoomOut"] = ("Zoom out", "缩小"),
            ["L.ZoomIn"] = ("Zoom in", "放大"),
            ["L.ZoomPreset"] = ("Zoom preset", "缩放比例"),
            ["L.FitWidth"] = ("Fit width", "适合宽度"),
            ["L.FitPage"] = ("Fit page", "适合页面"),
            ["L.ActualSize"] = ("Actual size — 100%", "实际大小 — 100%"),
            ["L.FindInDocument"] = ("Find in document (Ctrl+F)", "在文档中查找（Ctrl+F）"),
            ["L.Print"] = ("Print", "打印"),
            ["L.PrintTooltip"] = ("Print (Ctrl+P)", "打印（Ctrl+P）"),
            ["L.PrintPreparing"] = ("Preparing to print…", "正在准备打印…"),
            ["L.PrintProgressFormat"] = ("Printing page {0} of {1}", "正在打印第 {0} 页，共 {1} 页"),
            ["L.PrintCancelled"] = ("Printing cancelled", "已取消打印"),
            ["L.PrintedOne"] = ("Printed 1 page", "已打印 1 页"),
            ["L.PrintedMany"] = ("Printed {0} pages", "已打印 {0} 页"),
            ["L.PrintFailed"] = ("Could not print", "无法打印"),
            ["L.CancelPrint"] = ("Cancel printing", "取消打印"),
            ["L.PrinterLabel"] = ("Printer", "打印机"),
            ["L.CopiesLabel"] = ("Copies", "份数"),
            ["L.OrientationLabel"] = ("Orientation", "方向"),
            ["L.Portrait"] = ("Portrait", "纵向"),
            ["L.Landscape"] = ("Landscape", "横向"),
            ["L.AllPages"] = ("All pages", "全部"),
            ["L.CustomPages"] = ("Page range", "页码范围"),
            ["L.PagesExample"] = ("e.g. 1-3, 5, 8-10", "例如 1-3, 5, 8-10"),
            ["L.ColorLabel"] = ("Color", "颜色"),
            ["L.ColorOutput"] = ("Color", "彩色"),
            ["L.Monochrome"] = ("Black and white", "黑白"),
            ["L.UseSystemPrintDialog"] = ("Use the system print dialog…", "使用系统打印对话框…"),
            ["L.SystemDialogHint"] = (
                "Paper size, double-sided printing and other driver settings live in the system dialog.",
                "纸张大小、双面打印等更多设置请使用系统打印对话框。"),
            ["L.PrintWillPrintFormat"] = ("{0} page(s) will be printed", "将打印 {0} 页"),
            ["L.PreviewPageFormat"] = ("Preview: page {0} of {1}", "预览：第 {0} 页，共 {1} 页"),
            ["L.PrintPageRangeInvalid"] = (
                "Check the page range. For example: 1-3, 5, 8-10",
                "页码范围有误，例如：1-3, 5, 8-10"),
            ["L.NoPrintersFound"] = ("No printer is installed.", "没有可用的打印机。"),
            ["L.ToggleThumbnails"] = ("Toggle thumbnails", "显示或隐藏缩略图"),
            ["L.TwoPageView"] = ("Two-page view", "双页视图"),
            ["L.SinglePageView"] = ("Single-page view", "单页视图"),
            ["L.HideSidebar"] = ("Hide sidebar", "隐藏侧栏"),
            ["L.ShowSidebar"] = ("Show sidebar", "显示侧栏"),
            ["L.More"] = ("More", "更多"),
            ["L.ToolsAndPreferences"] = ("Tools & preferences", "工具与偏好"),
            ["L.DocumentDetails"] = ("Document details", "文档详情"),
            ["L.Theme"] = ("Theme", "主题"),
            ["L.Language"] = ("Language", "语言"),
            ["L.Navigate"] = ("NAVIGATE", "导航"),
            ["L.Pages"] = ("Pages", "页面"),
            ["L.Contents"] = ("Outline", "目录"),
            ["L.NoOutline"] = ("No outline in this PDF", "此 PDF 没有目录"),
            ["L.Bookmarks"] = ("Bookmarks", "书签"),
            ["L.HighlightSelection"] = ("Highlight selection", "高亮所选"),
            ["L.Underline"] = ("Underline", "下划线"),
            ["L.StrikeOut"] = ("Strikethrough", "删除线"),
            ["L.Squiggly"] = ("Squiggly underline", "波浪线"),
            ["L.ShowNote"] = ("Show note", "查看便签"),
            ["L.RemoveMarkup"] = ("Remove annotation", "移除标注"),
            ["L.MarkupRemoved"] = ("Annotation removed.", "已移除标注。"),
            ["L.NoMarkupHere"] = ("Nothing to remove here.", "这里没有可移除的标注。"),
            ["L.RemoveHighlight"] = ("Remove highlight", "移除高亮"),
            ["L.MarkupColors"] = ("Markup colours", "标注颜色"),
            ["L.HighlightColorLabel"] = ("Highlight", "高亮"),
            ["L.InkColor"] = ("Ink colour", "墨迹颜色"),
            ["L.InkWidthLabel"] = ("Thickness", "粗细"),
            ["L.InkColorLabel"] = ("Ink", "墨迹"),
            ["L.StartDrawing"] = ("Start drawing", "开始绘制"),
            ["L.StopDrawing"] = ("Stop drawing", "停止绘制"),
            ["L.Eraser"] = ("Eraser", "橡皮擦"),
            ["L.EraserModeOn"] = ("Erasing: drag over markup to remove it.", "擦拭模式：在标注上拖动即可擦除。"),
            ["L.EraserModeOff"] = ("Eraser off.", "擦拭模式已关闭。"),
            ["L.Erased"] = ("Removed {0} annotation(s).", "已擦除 {0} 处标注。"),
            ["L.InkMode"] = ("Draw (Ctrl+Shift+K)", "自由绘制（Ctrl+Shift+K）"),
            ["L.InkModeOn"] = ("Drawing: drag on the page to draw. Press again to select.", "自由绘制已开启：在页面上拖动即可绘制，再次按下回到选择。"),
            ["L.InkModeOff"] = ("Drawing off.", "自由绘制已关闭。"),
            ["L.InkAdded"] = ("Ink added.", "已添加墨迹。"),
            ["L.AddNote"] = ("Add note", "添加便签"),
            ["L.NoteTextLabel"] = ("Note", "便签内容"),
            ["L.NoteAdded"] = ("Note added.", "已添加便签。"),
            ["L.AddText"] = ("Add text", "添加文字"),
            ["L.TextAdded"] = ("Text added.", "已添加文字。"),
            ["L.TextPlacementHint"] = ("Click the page to place text · Esc closes text mode", "点击页面放置文字 · Esc 退出文字模式"),
            ["L.TextModeChip"] = ("Text mode · Esc exits", "文字模式 · Esc 退出"),
            ["L.TextModeExited"] = ("Text mode closed.", "已退出文字模式。"),
            ["L.TextReeditHint"] = ("Editing existing text · Esc places · the bin deletes this annotation", "正在编辑已有文字 · Esc 提交 · 垃圾桶删除这条标注"),
            ["L.TextReeditUnchanged"] = ("Nothing changed.", "没有改动。"),
            ["L.TextUpdated"] = ("Text updated.", "已更新文字。"),
            ["L.TextDiscarded"] = ("These words were discarded.", "已丢弃这段文字。"),
            ["L.TextEmptyDiscarded"] = ("No text was entered, so nothing was added.", "没有输入文字，未添加标注。"),
            ["L.TextDeleted"] = ("Text annotation deleted.", "已删除文字标注。"),
            ["L.TextRemoveAnnotation"] = ("Delete this annotation", "删除这条文字标注"),
            ["L.TextColourLabel"] = ("Text colour", "文字颜色"),
            ["L.TextColourWholeNote"] = ("The colour applies to the whole text", "颜色作用于整段文字"),
            ["L.TextSizeLabel"] = ("Text size", "字号"),
            ["L.TextConfirm"] = ("Place the text", "放置文字"),
            ["L.TextRotatedUnsupported"] = ("This page is rotated, so text would be drawn sideways. Adding text is disabled here.", "此页旋转过，文字会显示成侧向文字，这里不能添加文字。"),

            ["L.Undo"] = ("Undo (Ctrl+Z)", "撤销（Ctrl+Z）"),
            ["L.Redo"] = ("Redo (Ctrl+Y)", "重做（Ctrl+Y）"),
            ["L.Redone"] = ("Redone.", "已重做。"),
            ["L.SaveDocument"] = ("Save (Ctrl+S)", "保存（Ctrl+S）"),
            ["L.SaveAs"] = ("Save as…", "另存为…"),
            ["L.Saved"] = ("Saved.", "已保存。"),
            ["L.NothingToRedo"] = ("Nothing to redo.", "没有可重做的操作。"),
            ["L.Undone"] = ("Undone.", "已撤销。"),
            ["L.NothingToUndo"] = ("Nothing to undo.", "没有可撤销的操作。"),

            ["L.HighlightRemoved"] = ("Highlight removed.", "已移除高亮。"),
            ["L.NoHighlightHere"] = ("No highlight under the pointer.", "该位置没有高亮。"),

            ["L.AlreadyHighlighted"] = ("Already highlighted.", "已经高亮过了。"),
            ["L.AlreadyMarked"] = ("That text is already marked.", "该文本已经有同类标记。"),
            ["L.HighlightAdded"] = ("Highlight added. Save a copy to keep it.", "已添加高亮。保存副本才能保留。"),
            ["L.UnderlineAdded"] = ("Underline added.", "已添加下划线。"),
            ["L.StrikeOutAdded"] = ("Strikethrough added.", "已添加删除线。"),
            ["L.SquigglyAdded"] = ("Squiggly underline added.", "已添加波浪线。"),
            ["L.MarkupTab"] = ("Markup", "标注"),
            ["L.AnnotationList"] = ("Document markup", "文档标注"),
            ["L.NoAnnotations"] = ("No markup in this document yet", "此文档还没有标注"),
            ["L.AnnotationHighlight"] = ("Highlight", "高亮"),
            ["L.AnnotationUnderline"] = ("Underline", "下划线"),
            ["L.AnnotationStrikeOut"] = ("Strikethrough", "删除线"),
            ["L.AnnotationSquiggly"] = ("Squiggly underline", "波浪线"),
            ["L.AnnotationInk"] = ("Ink", "墨迹"),
            ["L.AnnotationNote"] = ("Note", "便签"),
            ["L.AnnotationFreeText"] = ("Text", "文字"),
            ["L.AnnotationCountFormat"] = ("{0} markup", "{0} 条标注"),

            ["L.SavedAs"] = ("Saved as {0}", "已另存为 {0}"),
            ["L.UnsavedAnnotations"] = ("Unsaved highlights", "有未保存的高亮"),
            ["L.UnsavedChangesTitle"] = ("Unsaved changes", "有未保存的更改"),
            ["L.UnsavedChangesMessage"] = ("{0} has unsaved highlights or ink. Save before closing?", "「{0}」有未保存的高亮或墨迹。关闭前要保存吗？"),
            ["L.Discard"] = ("Discard", "放弃"),
            ["L.SelectAllTooLarge"] = ("This document is too large to select all at once.", "文档过大，无法一次全选。"),
            ["L.ErrorSaveRecovered"] = ("The file could not be replaced because it is in use. Your changes are kept in {0}. Close whatever is using the file, then press Ctrl+S again.", "文件被占用，无法替换。修改已保留在 {0}；关闭占用程序后再按 Ctrl+S 重试。"),
            ["L.Markup"] = ("Markup", "标注"),

            ["L.AddBookmark"] = ("Add bookmark (Ctrl+D)", "添加书签（Ctrl+D）"),
            ["L.AddBookmarkLabel"] = ("Add bookmark", "添加书签"),
            ["L.NoBookmarks"] = ("No bookmarks in this document yet", "此文档还没有书签"),
            ["L.NoBookmarksHint"] = (
                "Use Add bookmark above, or press Ctrl+D to mark this position",
                "点击上方「添加书签」，或按 Ctrl+D 标记当前位置"),
            ["L.RemoveBookmark"] = ("Remove bookmark", "删除书签"),
            ["L.BookmarksList"] = ("Document bookmarks", "文档书签"),
            ["L.BookmarkPageFormat"] = ("Page {0}", "第 {0} 页"),
            ["L.RenameBookmark"] = ("Rename bookmark", "重命名书签"),
            ["L.BookmarkNameLabel"] = ("Name", "名称"),
            ["L.Save"] = ("Save", "保存"),
            ["L.AllBookmarks"] = ("All bookmarks", "全部书签"),
            ["L.NoBookmarksAnywhere"] = ("No bookmarks yet", "还没有任何书签"),
            ["L.BookmarkInFile"] = ("{0} · page {1}", "{0} · 第 {1} 页"),
            ["L.MoveBookmarkUp"] = ("Move up", "上移"),
            ["L.MoveBookmarkDown"] = ("Move down", "下移"),
            ["L.Tagline"] = ("A FEATHER-LIGHT PDF READER", "轻量 PDF 阅读器"),
            ["L.WelcomeTitle1"] = ("Your PDFs,", "你的 PDF，"),
            ["L.WelcomeTitle2"] = ("without the weight.", "轻一点。"),
            ["L.WelcomeSubtitle"] = (
                "Fast, quiet, and native on Windows, macOS, and Linux. No account, no clutter — just the page in front of you.",
                "在 Windows、macOS 和 Linux 上快速、安静、原生运行。无需账号，没有杂乱，只有眼前的页面。"),
            ["L.WelcomeMeta"] = ("PDFium  ·  .NET 10  ·  MIT licensed", "PDFium  ·  .NET 10  ·  MIT 许可"),
            ["L.Recent"] = ("RECENT", "最近打开"),
            ["L.Clear"] = ("Clear", "清除"),
            ["L.Copy"] = ("Copy", "复制"),
            ["L.SelectionStatusFormat"] = ("{0} characters selected", "已选择 {0} 个字符"),
            ["L.UpdateAvailableFormat"] = ("Update {0}", "更新到 {0}"),
            ["L.RestartToUpdateFormat"] = ("Restart to update {0}", "重启以更新 {0}"),
            ["L.UpdatingFormat"] = ("Updating… {0}%", "正在更新… {0}%"),
            ["L.UpdateNotInstalled"] = ("Updates are available in installed builds.", "自动更新仅适用于安装版。"),
            ["L.UpdateError"] = ("Could not check for updates.", "检查更新失败。"),
            ["L.CheckForUpdates"] = ("Check for updates", "检查更新"),
            ["L.SearchTitle"] = ("Find in document", "在文档中查找"),
            ["L.SearchSubtitle"] = ("Searches the PDF text layer", "搜索 PDF 文本层"),
            ["L.SearchPlaceholder"] = ("Search this PDF…", "搜索此 PDF…"),
            ["L.Find"] = ("Find", "查找"),
            ["L.Close"] = ("Close", "关闭"),
            ["L.MinimizeWindow"] = ("Minimize", "最小化"),
            ["L.MaximizeRestoreWindow"] = ("Maximize / restore", "最大化 / 还原"),
            ["L.CloseWindow"] = ("Close window", "关闭窗口"),
            ["L.ExitFullScreen"] = ("Exit full screen", "退出全屏"),
            ["L.FullscreenHint"] = (
                "Full-screen reading. Press Esc or F11 to exit; move the pointer to the top for the toolbar.",
                "已进入全屏阅读。按 Esc 或 F11 退出；将鼠标移到顶部可显示工具栏。"),
            ["L.PresentTooltip"] = ("Present (F5)", "播放演示（F5）"),
            ["L.PresentationMode"] = ("Presentation", "演示模式"),
            ["L.PresentPauseHint"] = ("Pause (Space)", "暂停（空格）"),
            ["L.PresentResumeHint"] = ("Resume (Space)", "继续（空格）"),
            ["L.PresentExit"] = ("Exit presentation", "退出演示"),
            ["L.PresentExitHint"] = ("Exit presentation (Esc)", "退出演示（Esc）"),
            ["L.PresentPreviousHint"] = ("Previous page (←)", "上一页（←）"),
            ["L.PresentNextHint"] = ("Next page (→)", "下一页（→）"),
            ["L.PresentPlaying"] = ("Auto-playing", "自动播放中"),
            ["L.PresentPaused"] = ("Paused", "已暂停"),
            ["L.PresentLastPage"] = ("Last page reached", "已到最后一页"),
            ["L.PresentReplay"] = ("Replay from start", "从头重播"),
            ["L.PresentReplayHint"] = ("Replay from start (Space)", "从头重播（空格）"),
            ["L.PresentIntervalButtonFormat"] = ("Every {0}s", "每 {0} 秒"),
            ["L.PresentIntervalCurrentFormat"] = ("Now {0}s", "当前 {0} 秒"),
            ["L.PresentIntervalSecondsFormat"] = ("{0}s", "{0} 秒"),
            ["L.PresentIntervalLabel"] = ("Auto-advance", "自动播放"),
            ["L.PresentIntervalTitle"] = ("Page interval", "翻页间隔"),
            ["L.PresentIntervalDescription"] = (
                "Starts after each page is fully shown. Transitions add extra time.",
                "每页完全显示后开始计时，不含过场动画。"),
            ["L.PresentIntervalTooltip"] = ("Choose page interval", "选择翻页间隔"),
            ["L.PresentDefault"] = ("Default", "默认"),
            ["L.PresentHintPages"] = ("Pages", "翻页"),
            ["L.PresentHintPause"] = ("Pause", "暂停"),
            ["L.PresentHintResume"] = ("Resume", "继续"),
            ["L.PresentHintAutoPlay"] = ("Auto-play", "自动播放"),
            ["L.PresentHintBack"] = ("Back", "返回浏览"),
            ["L.PresentHintCancelSelection"] = ("Cancel", "取消选择"),
            ["L.PresentHintWheelZoom"] = ("Wheel: zoom", "滚轮 缩放"),
            ["L.PresentHintDragPan"] = ("Drag: pan", "拖动 漫游"),
            ["L.PresentManual"] = ("Manual browsing", "手动浏览"),
            ["L.PresentStartHint"] = ("Start auto-play (Space)", "开始自动播放（空格）"),
            ["L.PresentToolBrowse"] = ("Browse", "浏览"),
            ["L.PresentToolInk"] = ("Ink", "墨迹"),
            ["L.PresentToolEraser"] = ("Eraser", "橡皮"),
            ["L.PresentToolUndo"] = ("Undo", "撤销"),
            ["L.PresentToolBrowseHint"] = ("Browse (V) · click a stroke to select; drag to pan when zoomed", "浏览（V）· 单击笔迹选中；放大后拖动漫游"),
            ["L.PresentToolInkHint"] = ("Ink (P) · temporary, not saved", "墨迹（P）· 临时，不保存"),
            ["L.PresentToolEraserHint"] = ("Eraser (E) · removes whole strokes", "橡皮（E）· 擦过即移除整条笔迹"),
            ["L.PresentToolUndoHint"] = ("Undo (Ctrl+Z)", "撤销（Ctrl+Z）"),
            ["L.PresentToolInkTemporaryHint"] = ("Temporary ink · visible only in this presentation, cleared on exit", "临时墨迹 · 仅本次演示可见，退出即清除"),
            ["L.PresentSelectionMove"] = ("Drag to move", "拖动移动"),
            ["L.PresentSelectionDelete"] = ("Delete", "删除"),
            ["L.PresentSelectionDeleteHint"] = ("Delete selected stroke", "删除选中的笔迹"),
            ["L.PresentZoomResetHint"] = ("100% = fit page. Click to reset (0)", "100% = 适合页面；点击回到 100%（0）"),
            ["L.PresentExitToastTitle"] = ("Presentation ended", "已退出演示"),
            ["L.PresentExitStatusFormat"] = ("Temporary ink cleared ({0}) · PDF not changed", "临时墨迹已清除（{0} 条）· 未写入 PDF"),
            ["L.PresentExitStatusClean"] = ("No temporary ink · PDF not changed", "无临时墨迹 · 未写入 PDF"),
            ["L.PresentHintExit"] = ("Exit", "退出"),
            ["L.PresentHintSpace"] = ("Space", "空格"),
            ["L.TrayShow"] = ("Show AirPDF", "显示 AirPDF"),
            ["L.TrayHide"] = ("Hide to tray", "隐藏到托盘"),
            ["L.TrayNewWindow"] = ("New window", "新建窗口"),
            ["L.TrayExit"] = ("Exit AirPDF", "退出 AirPDF"),
            ["L.TrayTooltip"] = ("AirPDF — PDF reader", "AirPDF — PDF 阅读器"),
            ["L.CloseSearch"] = ("Close search", "关闭搜索"),
            ["L.ClearSearch"] = ("Clear search", "清除搜索"),
            ["L.PreviousMatch"] = ("Previous match", "上一个匹配"),
            ["L.NextMatch"] = ("Next match", "下一个匹配"),
            ["L.NoMatchesTitle"] = ("No matches reached the page", "没有找到匹配内容"),
            ["L.NoMatchesHint"] = ("Try a shorter word or a different spelling.", "试试更短的词或不同的拼写。"),
            ["L.SearchFooter"] = ("Enter to search  ·  Esc to close", "Enter 搜索  ·  Esc 关闭"),
            ["L.Dismiss"] = ("Dismiss", "关闭提示"),
            ["L.DropToOpen"] = ("Drop to open", "松开以打开"),
            ["L.DropHint"] = ("Release the PDF anywhere in this window", "在窗口任意位置松开 PDF"),
            ["L.Ready"] = ("Ready", "就绪"),
            ["L.NoDocument"] = ("No document", "未打开文档"),
            ["L.OpenDialogTitle"] = ("Open a PDF", "打开 PDF"),
            ["L.PdfDocuments"] = ("PDF documents", "PDF 文档"),
            ["L.PasswordTitle"] = ("Password required", "需要密码"),
            ["L.PasswordHeading"] = ("This PDF is locked", "此 PDF 已加密"),
            ["L.PasswordLabel"] = ("Enter the document password", "输入文档密码"),
            ["L.PasswordRetry"] = ("That password did not work. Try again.", "密码不正确，请重试。"),
            ["L.PasswordEmpty"] = ("Enter a password to continue.", "请输入密码后继续。"),
            ["L.Unlock"] = ("Unlock", "解锁"),
            ["L.Cancel"] = ("Cancel", "取消"),
            ["L.OK"] = ("OK", "确定"),
            ["L.CouldNotOpen"] = ("Could not open PDF", "无法打开 PDF"),
            ["L.Page"] = ("Page", "页"),
            ["L.PageStatusFormat"] = ("Page {0} of {1}", "第 {0} / {1} 页"),
            ["L.PageLabelFormat"] = ("Page {0}", "第 {0} 页"),
            ["L.PageUpperFormat"] = ("PAGE {0}", "第 {0} 页"),
            ["L.PageCountOne"] = ("1 page", "1 页"),
            ["L.PageCountMany"] = ("{0} pages", "{0} 页"),
            ["L.Searching"] = ("Searching…", "正在搜索…"),
            ["L.SearchProgressFormat"] = ("{0} / {1} pages", "{0} / {1} 页"),
            ["L.SearchTruncated"] = ("(showing the first 250 matches)", "（仅显示前 250 条）"),
            ["L.NoMatches"] = ("No matches found", "没有找到匹配"),
            ["L.MatchOne"] = ("1 match", "1 个匹配"),
            ["L.MatchMany"] = ("{0} matches", "{0} 个匹配"),
            ["L.SearchFailed"] = ("Search failed", "搜索失败"),
            ["L.SearchError"] = ("AirPDF could not search this document.", "AirPDF 无法搜索此文档。"),
            ["L.Ocr"] = ("Recognize text in the whole document (OCR)", "识别整篇文档文字（OCR）"),
            ["L.OcrMenu"] = ("OCR options", "识别选项"),
            ["L.OcrMenuTitle"] = ("OCR", "OCR 文字识别"),
            ["L.OcrPageItem"] = ("Recognize this page", "识别本页文字"),
            ["L.OcrPrimaryDocument"] = ("Recognize the whole document (OCR)", "识别整篇文档文字（OCR）"),
            ["L.OcrPrimaryPage"] = ("Recognize text on this page (OCR)", "识别本页文字（OCR）"),
            ["L.OcrScopeHint"] = ("The main OCR button uses the selected scope.", "主 OCR 按钮会执行所选范围。"),
            ["L.OcrScopeDocumentSelected"] = ("Recognition scope set to the whole document.", "识别范围已设为整篇文档。"),
            ["L.OcrScopePageSelected"] = ("Recognition scope set to this page.", "识别范围已设为本页文字。"),
            ["L.OcrDocument"] = ("Recognize text in the whole document", "识别整篇文档的文字"),
            ["L.OcrProgressFormat"] = ("Recognizing text… {0} / {1} pages", "正在识别文字… {0} / {1} 页"),
            ["L.OcrPageProgress"] = ("Recognizing text on this page…", "正在识别本页文字…"),
            ["L.OcrDocumentDone"] = ("Text recognized. Search and selection now work in this document.", "识别完成：本文档已可搜索、选择和复制。"),
            ["L.OcrDone"] = ("Text recognized. Search and selection now work on this page.", "识别完成：本页已可搜索、选择和复制。"),
            ["L.OcrAlreadyHasText"] = ("This document already has a text layer.", "此文档已有文字层，无需识别。"),
            ["L.OcrPageAlreadyHasText"] = ("This page already has a text layer.", "此页已有文字层，无需识别。"),
            ["L.OcrNoTextFound"] = ("No text was found to recognize.", "没有识别到文字。"),
            ["L.On"] = ("On", "开"),
            ["L.Off"] = ("Off", "关"),
            ["L.OcrHighAccuracy"] = ("High-accuracy mode (more accurate, but slower)", "高精度模式（更准确但更慢）"),
            ["L.OcrHighAccuracyHint"] = ("Downloads about 30 MB on first use.", "首次启用会下载约 30 MB。"),
            ["L.OcrScopeLabel"] = ("Recognition scope", "识别范围"),
            ["L.OcrDefault"] = ("Default", "默认"),
            ["L.OcrModelDownloadStarting"] = ("Preparing the high-accuracy model download…", "正在准备下载高精度模型…"),
            ["L.OcrModelDownloading"] = ("Downloading high-accuracy model… {0}%", "正在下载高精度模型… {0}%"),
            ["L.OcrModelDownloadReady"] = ("High-accuracy model ready. High-accuracy mode is on.", "高精度模型已下载完成，高精度模式已开启。"),
            ["L.OcrModelDownloadFailed"] = ("Could not download the high-accuracy model. Check your connection and try again.", "高精度模型下载失败，请检查网络后重试。"),
            ["L.OcrModelDownloadCancelled"] = ("High-accuracy model download cancelled.", "已取消下载高精度模型。"),
            ["L.OcrQualityAccurateOn"] = ("High-accuracy mode on. Recognition is more accurate but slower.", "已开启高精度模式：更准确，但速度较慢。"),
            ["L.OcrQualityFastOn"] = ("Standard OCR mode on (faster).", "已切换到标准识别模式（更快）。"),
            ["L.OcrCancelled"] = ("Text recognition cancelled.", "已取消文字识别。"),
            ["L.OcrError"] = ("AirPDF could not recognize text in this document.", "AirPDF 无法识别此文档中的文字。"),
            ["L.OcrSuggestionBody"] = ("No text layer was found. Recognize it to search, select and copy the page.", "没有找到文字层。识别后即可搜索、选择和复制页面文字。"),
            ["L.CancelOcr"] = ("Cancel text recognition", "取消文字识别"),
            ["L.OpenError"] = ("AirPDF could not open this document.", "AirPDF 无法打开此文档。"),
            ["L.RenderError"] = ("This page could not be rendered.", "此页面无法渲染。"),
            ["L.BusyOpening"] = ("Opening {0}…", "正在打开 {0}…"),
            ["L.RecentJustNow"] = ("just now", "刚刚"),
            ["L.RecentMinutes"] = ("{0} min ago", "{0} 分钟前"),
            ["L.RecentHours"] = ("{0} hr ago", "{0} 小时前"),
            ["L.RecentDays"] = ("{0} d ago", "{0} 天前"),
            ["L.MetaTitle"] = ("Title", "标题"),
            ["L.MetaAuthor"] = ("Author", "作者"),
            ["L.MetaSubject"] = ("Subject", "主题"),
            ["L.MetaCreated"] = ("Created", "创建时间"),
            ["L.MetaCreator"] = ("Creator", "创建工具"),
            ["L.MetaProducer"] = ("Producer", "生成工具"),
            ["L.MetaPages"] = ("Pages", "页数"),
            ["L.MetaPdfVersion"] = ("PDF version", "PDF 版本"),
            ["L.MetaFileSize"] = ("File size", "文件大小"),
            ["L.MetaKeywords"] = ("Keywords", "关键词"),
            ["L.ErrorSaveDenied"] = ("The file could not be written. It may be read-only, or open in another program.", "无法写入文件：它可能是只读的，或正被其他程序打开。"),
            ["L.ErrorEditFailed"] = ("The change could not be applied.", "无法应用该修改。"),
            ["L.ErrorSaveFailed"] = ("The copy could not be written. Check the location and try again.", "无法写入副本，请检查保存位置后重试。"),
            ["L.ErrorNotFound"] = ("The file does not exist.", "文件不存在。"),
            ["L.ErrorAccessDenied"] = ("You do not have permission to read this file.", "没有权限读取此文件。"),
            ["L.ErrorPasswordRequired"] = ("This document is password protected.", "此文档受密码保护。"),
            ["L.ErrorInvalidPassword"] = ("The password is incorrect.", "密码不正确。"),
            ["L.ErrorCorrupt"] = ("The PDF appears to be damaged.", "此 PDF 似乎已损坏。"),
            ["L.ErrorUnsupported"] = ("This document uses an unsupported security scheme.", "此文档使用了不支持的安全方案。"),
            ["L.ErrorUnknown"] = ("AirPDF could not open this document.", "AirPDF 无法打开此文档。"),
            ["L.CopySelection"] = ("Copy selection", "复制选中内容"),
            ["L.SelectAll"] = ("Select all", "全选"),
            ["L.OpenContainingFolder"] = ("Show in folder", "打开所在文件夹"),
            ["L.LinkError"] = ("AirPDF could not open this link.", "无法打开此链接。"),
            ["L.OpenInNewWindow"] = ("Open in new window", "在新窗口中打开"),
            ["L.NewWindow"] = ("New window (Ctrl+N)", "新建窗口（Ctrl+N）"),
            ["L.NewTab"] = ("New tab", "新标签页"),
            ["L.NewTabHint"] = ("New tab (Ctrl+T)", "新建标签页（Ctrl+T）"),
            ["L.CloseTab"] = ("Close tab", "关闭标签页"),
            ["L.CloseOtherTabs"] = ("Close other tabs", "关闭其他标签页"),
            ["L.ErrorSaveInUse"] = ("The file is still open in another tab or window. Close it there, then save again.", "该文件仍在另一个标签页或窗口中打开，请先关闭它再保存。"),
            ["L.ErrorCloseAborted"] = ("The window could not be closed. Your changes are still open, so nothing was lost; try again.", "无法关闭窗口。修改仍处于打开状态，没有丢失；请重试。"),
            ["L.ExplorerError"] = ("AirPDF could not open the file's folder.", "无法打开文件所在文件夹。"),
            ["L.NavigateBack"] = ("Back to previous position (Alt+Left)", "返回上一个位置（Alt+Left）"),
            ["L.AutoScrollStarted"] = ("Auto-scroll on", "自动滚动已开启"),
            ["L.AutoScrollHintMove"] = (
                "Move up or down — farther is faster",
                "向上或向下移动鼠标，越远越快"),
            ["L.AutoScrollHintStop"] = ("Left-click or Esc to stop", "左键或 Esc 停止"),
            ["L.AutoScrollAtTop"] = ("At document start", "已到文档顶部"),
            ["L.AutoScrollAtBottom"] = ("At document end", "已到文档底部"),
            ["L.AutoScrollOn"] = (
                "Auto-scroll on. Move the pointer above or below the centre line to start.",
                "自动滚动已开启。向上或向下移动鼠标开始滚动。"),
            ["L.AutoScrollDown"] = ("Auto-scrolling down.", "正在自动向下滚动。"),
            ["L.AutoScrollUp"] = ("Auto-scrolling up.", "正在自动向上滚动。"),
            ["L.AutoScrollHiddenDown"] = (
                "Auto-scrolling down. Anchor hidden; move the mouse to show it again.",
                "正在自动向下滚动，锚点已隐藏。移动鼠标可再次显示。"),
            ["L.AutoScrollHiddenUp"] = (
                "Auto-scrolling up. Anchor hidden; move the mouse to show it again.",
                "正在自动向上滚动，锚点已隐藏。移动鼠标可再次显示。"),
            ["L.AutoScrollAtTopAnnouncement"] = (
                "At document start. Move down to continue.",
                "已到文档顶部。向下移动可继续。"),
            ["L.AutoScrollAtBottomAnnouncement"] = (
                "At document end. Move up to continue.",
                "已到文档底部。向上移动可继续。"),
            ["L.AutoScrollEnded"] = ("Auto-scroll ended.", "自动滚动已结束。"),
            ["L.PageNumberLabel"] = ("Page number", "页码"),
            ["L.ThumbnailsList"] = ("Page thumbnails", "页面缩略图"),
            ["L.OutlineList"] = ("Document outline", "文档目录"),
            ["L.SearchResultsList"] = ("Search results", "搜索结果"),
            ["L.RecentFilesList"] = ("Recently opened files", "最近打开的文件"),
            ["L.SearchBoxLabel"] = ("Search this PDF", "搜索此 PDF"),
            ["L.ZoomLevelLabel"] = ("Zoom level", "缩放比例"),
            ["L.ReadingProgressLabel"] = ("Reading progress", "阅读进度"),
            ["L.ThemeSystem"] = ("System", "跟随系统"),
            ["L.ThemeLight"] = ("Light", "浅色"),
            ["L.ThemeDark"] = ("Dark", "深色"),
            ["L.ThemeHighContrast"] = ("High contrast", "高对比度"),
            ["L.ThemeTooltipFormat"] = ("Theme: {0} — click to change", "主题：{0}（点击切换）"),
            ["L.CommandLineHelpTitle"] = ("AirPDF — command line", "AirPDF — 命令行"),
            ["L.CommandLineHelpBody"] = (
                "Usage: AirPDF [options] [file.pdf]\n\n" +
                "  -h, --help      Show this help\n" +
                "      --version   Show the application version\n" +
                "  --              Treat every following argument as a file path\n\n" +
                "AirPDF opens one document per window. When several files are given, " +
                "the first existing one is opened.",
                "用法：AirPDF [选项] [文件.pdf]\n\n" +
                "  -h, --help      显示此帮助\n" +
                "      --version   显示版本号\n" +
                "  --               其后所有参数都按文件路径处理\n\n" +
                "AirPDF 每个窗口只打开一个文档；给出多个文件时，只打开第一个存在的文件。"),
            ["L.CommandLineVersionFormat"] = ("AirPDF {0}", "AirPDF {0}"),
            ["L.ExtraFilesTitle"] = ("Only one document per window", "每个窗口只打开一个文档"),
            ["L.UnknownOptionsFormat"] = (
                "Ignored unrecognised arguments: {0}",
                "已忽略无法识别的参数：{0}"),
            ["L.ExtraFilesFormat"] = (
                "Opened: {0}\n\nIgnored: {1}",
                "已打开：{0}\n\n已忽略：{1}")
        };

    private ResourceDictionary? _dictionary;

    public string Language { get; private set; } = English;

    public bool IsChinese => string.Equals(Language, ChineseSimplified, StringComparison.OrdinalIgnoreCase);

    public string LanguageShortLabel => IsChinese ? "中" : "EN";

    public CultureInfo Culture => IsChinese
        ? CultureInfo.GetCultureInfo("zh-CN")
        : CultureInfo.GetCultureInfo("en-US");

    public event EventHandler? LanguageChanged;

    public void Apply(string? language)
    {
        var normalized = string.Equals(language, ChineseSimplified, StringComparison.OrdinalIgnoreCase) ||
                         (language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ?? false)
            ? ChineseSimplified
            : English;

        var changed = !string.Equals(Language, normalized, StringComparison.Ordinal) || _dictionary is null;
        Language = normalized;

        if (Application.Current is { } application)
        {
            var dictionary = new ResourceDictionary();
            foreach (var pair in Catalog)
            {
                dictionary[pair.Key] = IsChinese ? pair.Value.Zh : pair.Value.En;
            }

            if (_dictionary is not null)
            {
                application.Resources.MergedDictionaries.Remove(_dictionary);
            }

            application.Resources.MergedDictionaries.Add(dictionary);
            _dictionary = dictionary;
        }

        if (changed)
        {
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string T(string key) =>
        Catalog.TryGetValue(key, out var value)
            ? (IsChinese ? value.Zh : value.En)
            : key;

    public string Format(string key, params object[] args) =>
        string.Format(Culture, T(key), args);

    public string GetPdfFailureMessage(PdfFailure failure) => failure switch
    {
        PdfFailure.NotFound => T("L.ErrorNotFound"),
        PdfFailure.AccessDenied => T("L.ErrorAccessDenied"),
        PdfFailure.PasswordRequired => T("L.ErrorPasswordRequired"),
        PdfFailure.InvalidPassword => T("L.ErrorInvalidPassword"),
        PdfFailure.Corrupt => T("L.ErrorCorrupt"),
        PdfFailure.Unsupported => T("L.ErrorUnsupported"),
        _ => T("L.ErrorUnknown")
    };

    /// <summary>Removes this instance's resource dictionary from the application.</summary>
    public void Dispose()
    {
        if (_dictionary is not null && Application.Current is { } application)
        {
            application.Resources.MergedDictionaries.Remove(_dictionary);
        }

        _dictionary = null;
    }
}
