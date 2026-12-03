# 文本标注已知问题

分支：`feature/text-annotation-optimize`
复现构建：提交 `7806f21`（本地包 `AirPDF-text-annotation-7806f21-aot-win-x64.zip`）
状态：**未修复，仅记录**。本文只记录现象、已做的实验与代码阅读结论，修复另行安排。

## 问题 1：添加文字后双击，编辑框显示旧文字，PDF 中文字仍然存在

复现（用户描述）

1. 添加一段文字，PDF 中出现该文字。
2. 双击该文字（文字模式下单击也可以）。
3. 编辑框显示之前的文字，PDF 中该文字仍然存在。

说明

- 编辑框显示旧文字是预期行为：双击（或文字模式下单击）已有的文字标注会重新打开它编辑。
- 用户未说明双击后是否修改了文字、以何种方式确认或关闭。需要补充具体步骤，才能确定是哪一步导致页面没有更新。

Core 层实验（临时测试，未提交）

- 添加文字后，把同一标注移到另一个位置并更新：旧位置的墨迹被清除，但新位置没有任何墨迹。标注的矩形与内容都已正确写入。
- 同一位置只改文字（`AAAAAAAA` 改为 `BBBBBB`）：标注内容已更新，新位置墨迹量与添加时基本相同。旧文字是否同时被清除只看了墨迹量，未逐像素确认。

推测（未验证）

- 更新标注矩形（位置或大小变化）时，标注外观流的 BBox 可能仍是旧矩形。新绘制的文字落在 BBox 之外会被裁掉，留下的只是被裁剪后的旧文字部分，因而给人"PDF 里仍是旧文字"的印象。
- 相关代码：`PdfiumDocument.UpdateFreeText`（`src/AirPdf.Core/Pdfium/PdfiumDocument.Annotations.cs`），以及 `MainWindowViewModel.CommitTextAsync` 的重编辑分支。

## 问题 2：添加文字后双击，点击删除，PDF 中文字仍然存在

复现（用户描述）

1. 添加一段文字，PDF 中出现该文字。
2. 双击该文字，编辑框显示之前的文字。
3. 点击编辑框的删除（垃圾桶）按钮。编辑框关闭，但 PDF 页面仍显示该文字。

Core 层实验（临时测试，未提交）

- 添加文字后调用 `RemoveFreeTextMatchingAsync` 再渲染页面：墨迹已消失，即文档中的标注确实被删除。

代码阅读结论

- 页面仍显示文字，更可能是界面层删除后没有重绘页面。`MainWindowViewModel.DeleteReeditTargetAsync` 删除标注后没有调用 `RenderPage`，页面位图保持旧内容。
- 对照：撤销删除（`FreeTextRemovedStep` 的撤销）会经由 `AddFreeTextAsync` 调用 `RenderPage`，所以撤销后页面是正常的。
- 相关代码：`MainWindowViewModel.DeleteReeditTargetAsync`。

## 复现环境与边界

- 目前只在 Windows 本地包（AOT 构建）上观察到以上现象。Core 层实验写在 `tests/AirPdf.Core.Tests` 的临时测试中，测试文件已删除，未提交。
- 双页模式、Linux 与 macOS 未验证。

## 建议的后续工作（待确认）

1. 删除后调用 `RenderPage`（对应问题 2，改动很小，先做）。
2. 查清矩形变化后外观 BBox 的处理方式。可以改为新建标注再删除旧标注，或在更新时重建外观流（对应问题 1）。
3. 补充端到端测试：添加、双击、修改或删除，再检查页面渲染结果；覆盖同位置修改和换位两种情况。
