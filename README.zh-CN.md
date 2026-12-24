<p align="center">
  <a href="README.md">English</a> &nbsp;·&nbsp; <strong>简体中文</strong>
</p>

<p align="center">
  <img src="docs/welcome.png" alt="AirPDF 欢迎界面" width="860" />
</p>

<h1 align="center">AirPDF</h1>

<p align="center">一款轻量、跨平台的 PDF 阅读器，使用 .NET 与 Avalonia 构建。</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9pnsx3223qh1"><strong>Microsoft Store</strong></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/RyzenWang/AirPDF/releases/latest">最新发布</a>
</p>

<p align="center">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square" />
  <img alt="Avalonia 11" src="https://img.shields.io/badge/Avalonia-11.3-8B44AC?style=flat-square" />
  <img alt="MIT" src="https://img.shields.io/badge/license-MIT-2E6F63?style=flat-square" />
</p>

AirPDF 打开得快、渲染得稳，然后安静地退到页面后面。没有账号，没有云端，没有遥测，
也没有内嵌浏览器。整个阅读器就是一个小的 .NET 应用，界面用 Avalonia 手写。

> **状态：** 0.9.7。Windows 版可从 [Microsoft Store](https://apps.microsoft.com/detail/9pnsx3223qh1)
> 和 [GitHub Releases](https://github.com/RyzenWang/AirPDF/releases/latest) 获取；macOS 与 Linux
> 提供便携包。商店版本可能晚于 GitHub 发布。高亮、下划线、删除线、波浪线、墨迹、便签、
> 书签、标签页、Windows 自定义标题栏、撤销/重做、保存与 Windows / Linux / macOS 打印均已
> 可用。见[路线图](#路线图)。

![AirPDF 中文界面](docs/welcome-zh.png)

Windows 截图来自当前版本：文档标签和窗口按钮共享顶部一行。macOS 与 Linux 保留原生窗口边框，
标签栏位于其下。

## 截图

| 阅读（浅色） | 阅读（深色） |
| --- | --- |
| ![浅色主题下的阅读界面](docs/reading-light.png) | ![深色主题下的阅读界面](docs/reading-dark.png) |

![全文搜索与页面高亮](docs/search.png)

![应用内打印对话框：打印机、份数、方向、页码范围、颜色与实时预览](docs/print-dialog.png)

![一段被高亮的文字和下方的一条墨迹](docs/markup.png)

![侧栏中的单文档书签](docs/bookmarks.png)

以上截图取自当前版本的 Windows 构建（界面为英文；中文界面见上方欢迎页与下方 OCR 演示）。

## 功能

- **PDFium 原生渲染**，按实际显示比例解码，支持高 DPI。
- **连续滚动 + 页面虚拟化**，只渲染视口附近的页面。可见页面优先于缩略图渲染，页面位图按数量和
  内存上限淘汰，关闭标签页时 PDFium 会话在 UI 线程之外释放。
- **中键自动滚动**：在阅读画布按一下鼠标中键，指针处出现固定在视口里的锚点；鼠标移到锚点上
  方 / 下方即向文首 / 文末连续滚动，离中线越远越快（最高 960 DIP/s），回到中线停住。左键（本
  次点击被消费）、再按中键、`Esc`、滚轮、离开阅读区或失焦都会结束；到顶 / 到底不退出，反向即
  可继续。滚动中鼠标静止 2 秒，锚点自动淡出而滚动继续；移动超过 2 DIP 立即回来。
- **Windows 标题栏即标签栏**：44px 顶部栏同时承载品牌、打开、文档标签和最小化/最大化/关闭；
  下方工具栏不变。拖动空白区域移动窗口，双击最大化，悬停最大化按钮可使用 Windows 11
  Snap Layouts。按 `F11` 进入纯内容阅读模式：标签栏、工具栏、状态栏和缩略图栏全部隐藏，
  页面自动适配新的可用宽度，只留下页面内容。将鼠标移到屏幕顶部会临时显示标题栏和工具栏，
  可从标题栏拖动窗口或点击退出全屏；鼠标回到页面后重新隐藏。按 `Esc` 或 `F11` 退出时恢复
  进入全屏前的缩放和缩放模式；也可以从屏幕最顶部拖动移出全屏。退出后恢复普通或最大化
  状态，并恢复全部界面元素。右键空白标题栏或按 `Alt+Space` 打开原生
  窗口菜单；窗口非活动时按钮自动淡化。macOS 与 Linux 保留原生窗口边框。
- **播放演示**：点击工具栏的 ▶ 或按 `F5`，从当前页进入全屏单页演示。每页落稳后默认停留
  2 秒（`320ms` 的轻推淡入过场另计）；底栏可选 2 / 5 / 10 / 15 秒，并显示当前页倒计时环、
  暂停/继续、上一页/下一页与退出。播放中鼠标静止 2.4 秒后底栏自动收起（首次进入的按键提示
  4.2 秒后淡出），移动鼠标或按键立即唤回。空格暂停/继续，方向键手动翻页，`Esc` 或 `F11`
  退出；最后一页停留满一个间隔后停下、不循环，可从头重播。退出恢复原窗口与缩放，并停在退出时
 显示的页；系统关闭动画时直接切页。
- **「更多」菜单**：工具栏最右侧的 `⋯` 按钮收纳了打印、显示 / 隐藏侧栏、语言、主题和文档详情；
  查找、OCR、播放演示、单页 / 双页视图仍留在工具栏。语言和主题会显示当前值，并向左展开带勾选的
  二级菜单；支持方向键、Tab、Enter 与 Esc。
- **页码导航靠左**：上一页 / 下一页和当前页输入框位于工具栏最左侧，与缩略图栏对齐；
  标注与缩放工具组仍在中间。
- **单页 / 双页视图**：工具栏视图按钮默认使用单页模式；双页模式下连续页面在同一虚拟化画布中
  并排显示。
- **缩略图侧栏与文档目录**，长文档也能快速跳转。
- **全文搜索**，结果按页分组，在页面上绘制匹配框，并在扫描长文档时显示进度。
- **扫描件文字识别（OCR）**：工具栏 OCR 按钮执行小箭头菜单里选中的识别范围——默认整篇文档，也可以切到
  本页文字；页面右键菜单里同样有 OCR 子菜单，可选整篇或本页。已有文字层的页面自动跳过。菜单里还有
  **高精度模式**：首次开启会下载更大的 PP-OCRv6 small 模型（约 30 MB，只下载一次），速度约慢一倍，
  但对困难的扫描件更准。标准档使用内嵌的 tiny 模型，完全离线、不会下载任何东西。识别过程中页面有
  扫描光束、按钮显示进度环、缩略图逐页打勾；完成时刚变为可搜索的文字会闪一次高亮。推理是纯托管
  CPU 代码，不依赖原生 OCR 库。
- **文本选择与复制**：拖动选择字符或跨页文本，双击选词，`Ctrl+A` 全选（最多 1,000 页），
  `Ctrl+C` 复制。
- **自动记忆阅读位置**：记住页码和页内位置，下次打开同一文档时自动恢复。
- **按文档记忆缩放**：适合宽度、适合页面，或精确比例，下次打开原样恢复。
- **缩放**：适合宽度、适合页面、实际大小、预设比例、`Ctrl` + 滚轮。
- **打印（Windows、Linux、macOS）**：`Ctrl+P` 或「更多 → 打印」打开带实时预览的打印对话框：
  打印机、份数、纵向/横向、全部页面或自填页码范围、彩色/黑白。Windows 上「使用系统打印
  对话框…」打开原生属性表，纸张大小、双面等驱动设置在那里改；Linux 与 macOS 把快照交给 CUPS 的
  `lp`。打印任务打印的是文档快照，所以尚未保存的高亮和墨迹也会印出来，打印期间还能继续
  滚动阅读；状态栏显示逐页进度和取消按钮。
- **加密 PDF**：会弹出密码输入框。
- **浅色 / 深色 / 高对比度主题**，首次启动跟随系统，可在「更多 → 主题」中直接选择。
- **状态栏**显示页码位置与阅读进度百分比。
- **高亮、下划线、删除线、波浪线、墨迹与便签**：选中文本后，用选区上方的浮动工具条加高亮、下划线、删除线或波浪线；
  工具条右侧的色点沿用高亮调色盘。`Ctrl+Shift+K` 或笔按钮开启自由绘制，笔旁的箭头打开墨迹颜色与粗细，
  粗细会按实际笔迹预览。便签也在右键菜单里，文本标注同样可从那里移除；同一菜单的「添加文字」不是弹框输入：鼠标会带上 T 标记并预览框体，单击即在落点打开就地输入框，上方的格式条可以改颜色和字号，新文字的颜色会按落点处的页面明暗自动取深色或浅色。模式会一直保持，可以接着点别处继续写，按 `Esc` 退出；输入时 `Esc` 提交、`Enter` 换行，双击已放置的文字标注可以重新编辑；文字模式下单击已放置的文字标注，同样会重新打开它。工具栏上笔按钮旁也有文字模式按钮。侧栏的「标注」页按页列出所有标注，点击即可跳转。
  每次标注修改都能撤销与重做（工具栏按钮或 `Ctrl+Z` / `Ctrl+Y`，保留最近 100 步），`Ctrl+S` 直接保存到当前文档。
- **单文档书签**：`Ctrl+D` 标记当前位置，侧栏新增书签页按文件保存；双击可重命名，可拖拽排序，欢迎页还会汇总所有文档的书签，点一下直接跳回去。
- **超链接**：文档内跳转会跳到目标页，`http`/`https`/`mailto` 链接交给系统打开，
  鼠标移上去变成手型。
- **多窗口**（`Ctrl+N`，或把当前文件在新窗口中打开），各窗口共享同一份设置、
  主题和语言。
- **系统托盘**：托盘图标可恢复隐藏的窗口；菜单可以隐藏所有窗口、新建窗口或退出。
  关闭窗口仍会退出应用，选择「隐藏到托盘」可保持文档继续打开。Linux 上是否显示
  托盘图标取决于桌面环境是否支持 StatusNotifier / AppIndicator。
- **标签页保留完整文档状态**：`Ctrl+T` 在同一窗口里再开一份文档，每个标签各自保留缩放、
  滚动位置、搜索结果和阅读位置。关闭最后一个窗口后，下次启动会恢复打开的标签、顺序和当前标签，
  不存在的文件自动跳过；标签右键可打开所在文件夹。当前标签是暖白胶囊；标签过多时标签栏横向滚动，`+` 先跟随
  最后一个标签，溢出后固定在可见区域右缘。标签可拖动换位；拖到标签栏左右边缘时自动滚动，
  换位时带有短促的滑动动画。右键标签可关闭当前标签或关闭其他标签页。品牌区域就是主页入口，
  不再单独占用一个标签。
- **使用 NativeAOT**：所有发布版均提前编译，窗口出现时间从数秒降到一秒以内。
- **返回上一个位置**：目录、缩略图、搜索或页码跳转后，`Alt+Left` 回到跳转前。
- **右键菜单**：复制选中内容、全选、打开文件所在文件夹。
- **无障碍**：工具栏按钮、输入框和列表都带有供屏幕阅读器识别的名称。
- **默认英文，可切换简体中文**，在「更多 → 语言」或按 `Ctrl+Shift+L` 即时切换。
- **拖放打开**、命令行打开、最近文件列表。
- **安装版自动更新**：Velopack 安装版会检查 GitHub、后台下载并提示重启；Microsoft Store
  版本走商店更新；便携版和源码运行不自动更新。
- **键盘操作**，以及一条克制的状态栏。
- **阅读路径不产生网络请求**；只有 Velopack 安装版检查更新时会访问 GitHub。

## OCR 演示

扫描件识别完成后，正文立即变成可选文本；在页面上右键并选择「全选」，可以一次选中整篇已识别的文字。以下为当前版本的实录。

![OCR 完成后通过右键「全选」选中整篇文字](docs/ocr-select-all-zh.gif)

## 技术栈

| 层 | 选择 | 原因 |
| --- | --- | --- |
| 运行时 | .NET 10 (LTS) | 一个现代运行时覆盖三大桌面平台。 |
| 界面 | Avalonia 11 | 一套 XAML 代码生成原生桌面窗口。 |
| 窗口 | Avalonia + `Win32Properties` | Windows 标签栏兼作自定义标题栏；`HTMAXBUTTON` 恢复 Windows 11 Snap Layouts。macOS / Linux 保留原生窗口装饰。 |
| 渲染 | PDFium | 浏览器同款开源 PDF 引擎；阅读期间常驻一个文档句柄。 |
| 位图传输 | SkiaSharp | 快速、可控的像素处理。 |
| 文本层 | PDFium（`FPDFText_*`） | 由渲染同一引擎按阅读顺序给出字符，搜索、选择与旋转页和实际绘制一致；元数据与目录也由 PDFium 提供，并且只在打开对应面板时加载。 |
| OCR | `Sdcb.SimdPaddleOCR`（PP-OCRv6 tiny；small 按需下载） | 纯托管 PP-OCRv6 推理；tiny 内嵌、完全离线，可选的高精度 small 模型首次开启时下载一次。扫描页无需原生 OCR 库即可变成可搜索文本。 |
| MVVM | CommunityToolkit.Mvvm | 小而克制的源生成 MVVM。 |
| 编译方式 | NativeAOT（Windows、Linux、macOS） | 启动时无 JIT：Windows 实测首窗 0.7 秒，对比 5.0 秒。 |

## 从源码运行

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download)。Windows 10/11、
macOS 13+，或现代 Linux 桌面（X11 / Wayland）均可。Windows 11 支持从自定义最大化按钮
唤起 Snap Layouts；Windows 10 使用同样的自定义标题栏，但没有 Snap 弹层。

```bash
git clone https://github.com/RyzenWang/AirPDF.git
cd AirPDF
dotnet run --project src/AirPdf.App
```

也可以通过按钮、拖放，或命令行参数打开 PDF：

```bash
dotnet run --project src/AirPdf.App -- /path/to/document.pdf
```

## 构建与测试

```bash
dotnet restore AirPdf.sln
dotnet build AirPdf.sln -c Release
dotnet test AirPdf.sln -c Release
```

Linux 构建在 Ubuntu 22.04 上产出，因此需要 glibc 2.35 或更高（Ubuntu 22.04+、Debian 12+）。
NativeAOT 会链接构建机的 glibc，更老的发行版无法启动该二进制。
发布 NativeAOT 版本还需要 C++ 工具链：Windows 上需要 MSVC 生成工具与 Windows SDK，
macOS 上需要 Xcode，Linux 上需要 clang。普通的 `dotnet build` 不需要。

测试目前共 **294 个**（Core 124 个，App 170 个）。测试使用 `tests/Assets/sample.pdf`，
一份八页的示例文档，覆盖英文、中文、混合排版和搜索坐标。`AirPdf.App.Tests` 还包含
Headless Avalonia 测试，覆盖 XAML 与标签栏、打开、搜索、选择、缩放、语言切换、
阅读位置恢复，以及 Windows Snap Layouts 的 hit-test 标记。

## 发布

```bash
dotnet publish src/AirPdf.App -c Release -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true
```

NativeAOT，也是所有发布版使用的方式：

```bash
dotnet publish src/AirPdf.App -c Release -r win-x64 `
  -p:PublishAot=true `
  -p:StripSymbols=true
```

支持 `win-x64`、`win-arm64`、`linux-x64`、`linux-arm64`、`osx-x64`、
`osx-arm64`。

### 安装包与自动更新

Tag 发布会使用 [Velopack](https://velopack.io/) 生成：

- **Windows x64：[Microsoft Store](https://apps.microsoft.com/detail/9pnsx3223qh1)** —— 推荐，更新由商店推送
- Windows x64 便携版：`AirPDF-win-Portable.zip`，解压后直接运行 `AirPdf.exe`
- macOS arm64 / x64：`AirPDF-osx-*-Portable.zip`，解压后把 `AirPDF.app` 拖进「应用程序」
- Linux x64：便携 `.tar.gz`

**安装器暂不提供。** 当前版本未签名，`Setup.exe` 和 `.pkg` 首次启动会被 SmartScreen 与
Gatekeeper 拦下，用户会以为阅读器本身有问题。便携包照常提供，首次启动可能仍需在 Windows
点「更多信息 → 仍要运行」，或在 macOS 上右键 →「打开」。配置好签名证书后会恢复提供安装器。

Velopack 安装版会检查 GitHub 上的稳定版，后台下载并显示“重启以更新”。
Microsoft Store 版本由商店更新；便携版和源码运行不会自动更新。

工作流包含可选的 Windows 代码签名以及 macOS 签名 / 公证步骤。证书获取与
Secrets 配置见 [docs/SIGNING.md](docs/SIGNING.md)，发布流程见
[docs/DISTRIBUTION.md](docs/DISTRIBUTION.md)。

`packaging/signing/Set-SigningSecrets.ps1` 会校验证书并上传为 Secret。
**Signing check** 工作流可以在不发布任何版本的前提下验证配置：

```bash
gh workflow run signing-check.yml --repo RyzenWang/AirPDF
```

未配置签名时仍会生成未签名安装包，Windows SmartScreen 和 macOS Gatekeeper
可能要求确认。

## 快捷键

| 快捷键 | 操作 |
| --- | --- |
| `Ctrl+O` / `Cmd+O` | 打开 PDF |
| `Ctrl+W` / `Cmd+W` | 关闭标签页（有未保存标注时先询问） |
| `Ctrl+N` / `Cmd+N` | 新建窗口 |
| `Ctrl+T` / `Cmd+T` | 新建标签页 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 下一个 / 上一个标签页 |
| `Ctrl+F` / `Cmd+F` | 在文档中查找 |
| `Ctrl+P` / `Cmd+P` | 打印（Windows、Linux、macOS） |
| `Ctrl+D` / `Cmd+D` | 在当前位置添加书签 |
| `Ctrl+Shift+H` / `Cmd+Shift+H` | 高亮选中的文本 |
| `Ctrl+Shift+K` / `Cmd+Shift+K` | 开关自由绘制（墨迹） |
| `Ctrl+S` / `Cmd+S` | 保存当前文档（含高亮） |
| `Ctrl+Shift+S` / `Cmd+Shift+S` | 另存为… |
| `Ctrl+Z` / `Cmd+Z` | 撤销上一次标注修改（保留最近 100 步） |
| `Ctrl+Y` / `Cmd+Y` | 重做 |
| `F3` / `Shift+F3` | 下一个 / 上一个匹配 |
| `Alt+Left` | 返回上一个位置 |
| `Alt+Space` | 打开窗口系统菜单（Windows） |
| 在文字上拖动 | 选择字符 |
| 双击文字 | 选择一个单词 |
| `Ctrl+C` / `Cmd+C` | 复制选中文本 |
| `Ctrl+A` / `Cmd+A` | 全选文档文本（最多 1,000 页） |
| `Enter` | 跳转到输入的页码，或执行搜索 |
| `Esc` | 退出绘制/擦拭模式、取消选择、关闭搜索、忽略错误、退出全屏 |
| `Ctrl++` / `Ctrl+-` | 放大 / 缩小 |
| `Ctrl+0` | 适合页面 |
| `Ctrl+1` | 实际大小 |
| `Ctrl+2` | 适合宽度 |
| `Ctrl` + 滚轮 | 缩放 |
| `Ctrl+Shift+L` | 切换英文 / 简体中文 |
| `F5` | 从当前页播放演示 |
| `F11` | 全屏 |
| `↑` / `↓` | 向上 / 向下滚动一小段 |
| `Page Up` / `Page Down` | 向上 / 向下滚动一屏 |
| `Home` / `End` | 跳到文档开头 / 结尾 |

在页面区域点击右键，可以复制选中内容、全选文档，或打开文件所在文件夹。

## 项目结构

```
src/
  AirPdf.Core/          PDF 服务、模型、设置
  AirPdf.App/           Avalonia 桌面应用
tests/
  AirPdf.Core.Tests/    打开、渲染、搜索、错误处理测试
  AirPdf.App.Tests/     Headless 视图模型与页面布局测试
  Assets/               可复现的示例 PDF 与 HTML 源文件
docs/                   截图与架构说明
```

`AirPdf.Core` 不依赖 Avalonia，可以被 CLI、测试或其他前端复用。PDFium 不是
线程安全的，所以所有原生调用在一个进程级优先级门下串行执行。页面位图通过一个小型
按文档隔离的池复用，并按当前页附近的小窗口淘汰，避免长文档占用过多内存。

Windows 上使用 `SystemDecorations.BorderOnly` 和扩展客户区替换系统标题栏；
最大化按钮通过 `Win32Properties` 暴露为 `HTMAXBUTTON`，由一个小型 `WM_NCMOUSEMOVE`
钩子维护 hover 状态，Windows 11 负责显示 Snap Layouts。右键标题栏空白处或按
`Alt+Space` 时，通过 `GetSystemMenu` / `TrackPopupMenu` 打开原生系统菜单；
`Activated` / `Deactivated` 事件控制窗口按钮的淡化。其他平台不启用这层自定义窗口。

## 已知限制

- 暂无表单填写或 PDF 文字编辑。
- 打印支持 Windows、Linux 与 macOS（Unix 一侧需要 CUPS 的 `lp` 与 `lpstat`；方向、颜色
  是否生效取决于队列的驱动）。
- 链接只跟随 `http`、`https` 和 `mailto`；`Launch` 和远程 `GoTo` 动作会被忽略，
  文档无法借此启动程序。
- 标签页就是文档会话；品牌区域是主页入口，不是单独标签。关闭最后一个文档标签会回到主页，
  `Ctrl+W` 会先确认是否丢弃未保存的标注。
- Windows 11 支持 Snap Layouts；Windows 10 只有同样的自定义按钮，没有 Snap 弹层。
- 自定义标题栏目前只在 Windows 启用；macOS 与 Linux 保留原生窗口装饰，标签栏位于其下。
- 只有配置维护者签名密钥后，发布包才会签名；未签名版本可能触发平台警告。
- 移动端与浏览器端不在本项目范围内。
- OCR 通过内嵌的 PP-OCRv6 tiny 模型支持中文、英文和常见拉丁文字。它面向可读性而非
  档案级精度；识别不会自动开始，扫描页在用户主动识别前仍是一张普通图片。

## 路线图

- [x] PDF 超链接与文档内跳转
- [x] 原生打印（Windows、Linux、macOS）
- [x] 单文档书签
- [x] 旋转页（链接、搜索高亮、文本选择）
- [x] 高亮、下划线、删除线、波浪线批注，配合「保存副本」
- [x] 墨迹与便签批注，以及标注侧栏
- [x] 多窗口
- [x] 标签页
- [x] 标签栏 / 标题栏合一，并支持 Windows 11 Snap Layouts
- [x] Windows 标题栏系统菜单与非活动窗口按钮状态
- [ ] 更多界面语言（当前已有英文与简体中文）
- [ ] 配置正式 Windows 签名与 Apple 公证凭据
- [x] NativeAOT（Windows、Linux、macOS 均已使用）
- [x] 缩放、搜索、语言切换和更新的 UI / 端到端测试
- [x] 扫描件 OCR：只有页面图片的 PDF 可按需识别，识别后即可选择、搜索和复制文字。
  内嵌的 PP-OCRv6 tiny 模型让该功能离线可用，也不引入原生依赖。

## 参与贡献

请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md)。项目遵循
[Contributor Covenant](CODE_OF_CONDUCT.md)。安全问题请按
[SECURITY.md](SECURITY.md) 私下报告。

## 许可证

AirPDF 使用 [MIT License](LICENSE)。第三方组件与许可证见
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

---

<sub>English: [README.md](README.md)</sub>
