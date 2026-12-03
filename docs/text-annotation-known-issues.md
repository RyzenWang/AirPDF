# 文本标注已知问题

分支：`feature/text-annotation-optimize`
状态：**两个问题均已修复**（见文末"修复"）。以下保留现象与定位过程，便于回溯。

## 问题 1：添加文字后双击改字，页面不更新

现象（用户报告）

1. 添加一段文字，PDF 中出现该文字。
2. 双击该文字（文字模式下单击也可以），编辑框显示之前的文字。
3. 确认修改后，页面上看不到新文字，旧文字仍在。

说明：编辑框显示旧文字是预期行为，双击（或文字模式下单击）已有的文字标注会重新打开它编辑。

原因

- Core 层的实验显示：把标注移动到新矩形后更新，旧位置的墨迹被清除，**新位置没有任何墨迹**；标注的矩形和内容都已正确写入。
- 原因是 PDFium 不会随标注矩形变化重建外观流。原地改写时，新绘制的对象落在旧矩形的 BBox 之外，被整块裁掉，所以页面看起来没有变化。

修复

- `UpdateFreeText` 改为**先创建新标注，再删除旧标注**，而不是原地改写：新标注的外观按新矩形生成为合适的大小。若删除旧标注失败，则撤回新建的标注，文档保持原样。
- 同一位置只改文字的情况仍然正常。
- 附带修复：早期在没有字体的机器上写成 FreeText 的标注，在有字体后重编辑时也能正常绘制（新标注按 stamp 重建）。

## 问题 2：添加文字后双击，点击删除，页面仍有文字

现象（用户报告）

1. 添加一段文字，PDF 中出现该文字。
2. 双击该文字，编辑框显示之前的文字。
3. 点击编辑框的删除（垃圾桶）按钮。编辑框关闭，但 PDF 页面仍显示该文字。

原因

- 文档层的删除是有效的：Core 层删除标注后重新渲染，墨迹确实消失。
- 页面仍显示文字的原因是界面层删除后**没有重绘页面**：`DeleteReeditTargetAsync` 删除标注后直接返回，页面位图保持旧内容。
- 对照：撤销删除会经由 `AddFreeTextAsync` 调用 `RenderPage`，所以撤销后页面正常。

修复

- `DeleteReeditTargetAsync` 删除成功后调用 `RenderPage(pageNumber)`，页面立即重绘为不含该文字的状态。

## 测试

- `tests/AirPdf.Core.Tests/TextAnnotationEditTests.cs`
  - `UpdateFreeText_MovingTheBox_DrawsAtTheNewBoxAndClearsTheOldOne`：新位置有墨迹，旧位置干净。
  - `UpdateFreeText_ReplacingTheWords_RemovesTheOldOnes`：长文字改为一个字符后，墨迹显著减少，说明旧文字没有残留。
- `tests/AirPdf.App.Tests/EndToEndTests.cs`
  - `DeletingAReeditedText_RepaintsThePageWithoutTheWords`：删除后页面渲染版本递增（`ImageRevision`），标注消失。
  - 已做变异检查：去掉 `RenderPage` 后该测试失败，确认它能抓住这个缺陷。

## 复现环境与边界

- 问题在 Windows 本地包（AOT 构建）上观察到；修复的自动化验证在 Windows 上完成。
- 双页模式、Linux 与 macOS 未验证。
