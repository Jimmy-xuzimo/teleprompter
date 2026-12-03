# 扩展屏提词器

面向录制、直播和演讲的开源提词器。主屏负责选稿、排版和播放控制，选中的一块扩展屏全屏显示正文。只有一块屏幕时，可以直接在主控预览排练。

[项目介绍](https://jimmy-xuzimo.github.io/teleprompter/) · [在线使用](https://jimmy-xuzimo.github.io/teleprompter/app/) · [下载 1.0.0](https://github.com/Jimmy-xuzimo/teleprompter/releases/tag/v1.0.0)

## 选择版本

| 版本 | 使用方式 |
| --- | --- |
| Windows 安装版 | Windows 11 x64。安装到当前用户，可从开始菜单启动，安装时可选桌面快捷方式。 |
| Windows 便携版 | Windows 11 x64。将 ZIP 解压到可写目录后启动，工作区保存在程序旁的 Data 目录。 |
| 网页版 | 桌面浏览器可打开主控和输出窗口，手动拖动到扩展屏。iPad 和 Android 平板可使用触屏主控与预览。平板上的独立扩展桌面取决于设备、系统及浏览器的窗口能力。 |

建议使用新版 Edge、Chrome、Firefox 或 Safari。请在同一设备、同一浏览器及同一配置文件中打开主控和输出。网页的两窗口连接经浏览器在本机协调。

## 功能

- 调整每分钟字数或固定像素速度，使用倒计时、逐行、翻页、段落和标记定位。
- 调整字体、字号、颜色、字距、行距、段距、留白和阅读区域，独立切换水平与垂直镜像。
- 导入 TXT、DOCX 和 Markdown。支持草稿、队列、排版预设、改键和工作区备份。
- 一键黑屏。恢复显示后保留暂停状态，等操作者开始播放。

## 数据和安装

Windows 已含 .NET 运行时，需要 Microsoft Edge WebView2 x64。缺少时可从微软下载运行组件。安装包当前未做数字签名，Windows 首次运行时可能显示 SmartScreen 提示。[WebView2 下载](https://developer.microsoft.com/microsoft-edge/webview2/#download-section)

两版均可直接使用。Windows 把稿件写到本机文件，网页版由浏览器在设备上读取导入文件，将稿件和设置存在 IndexedDB。清除浏览器站点数据会清掉本地工作区。可随时导出 JSON 工作区备份，在网页版和 Windows 版之间手动迁移。

## 开发

| 目录 | 内容 |
| --- | --- |
| [windows/](windows/) | WPF 桌面应用、测试、Inno Setup 安装脚本 |
| [web/](web/) | React 提词器、浏览器测试、静态部署配置 |
| [site/](site/) | GitHub Pages 介绍页 |
| [brand/](brand/) | 统一图标的 SVG 源文件 |

Windows 构建和安装见[桌面使用手册](windows/README.md)，网页版开发、自托管与子路径构建见[网页使用手册](web/README.md)。源码采用 [MIT 许可证](LICENSE)，随包附带第三方许可。
