# 扩展屏提词器网页版

本项目是 Windows 提词器的 Web 版本，采用同一套读稿习惯。可在 Windows、macOS 和 Linux 的桌面浏览器上打开两扇窗口，也可在 iPad 和 Android 平板上用触控操作主控和预览。平板扩展屏及独立窗口能力由设备和系统提供。两窗口控制、稿件解析和稿件库都在浏览器本地运行。

## 使用

1. 用同一浏览器配置文件打开主控。点击「打开输出窗口」，把新窗口拖到选定的扩展屏，在输出页点击「全屏」，再回主控操作。若弹窗被拦截，可用界面上的链接手动打开，并将它移到新的浏览器窗口。
2. 支持多显示器定位且已授权时，可先在「输出屏与播放」中点「识别显示器」再选择输出位置。Linux 桌面环境若忽略窗体定位，使用手动拖窗。在 macOS 上，可检查系统设置「桌面与程序坞」中的「显示器具有单独的空间」。
3. 空格播放或暂停，↑ ↓ 逐行，← → 调速，B 黑屏，Page Up / Page Down 翻页，Home / End 跳到稿首和稿尾。Ctrl + Page Up / Page Down 在段落或标记间跳转。主控页面得到键盘焦点时快捷键可用，编辑区域保留正常输入操作。「快捷键」可改键。
4. 默认速度 180 字/分钟，按正文中的字词数量和完整滚动距离估算。中文按字计，连续字母数字按词计，标点和空格不计。也可改用固定像素/秒。编辑后的草稿点击「应用正文」才会更新输出。
5. 支持 TXT、DOCX、Markdown 导入与 UTF-8 TXT 导出。文本支持 UTF-8、带 BOM 的 UTF-16 和可选的 GB18030。工作区备份是与 Windows 版兼容的 JSON，交换备份后请在当前电脑重新选择显示器。

已打开并加载完成的主控与输出，在公网短时断开时可继续本机播放和控制。首次访问及刷新需要连接服务器。浏览器清理本网站数据会清除本地稿件，正式使用前可下载一份工作区备份。每位操作者用自己的浏览器配置文件。

## 开发和验证

- 安装 Node.js 22.16 或更高版本。用 `npm ci --ignore-scripts` 安装锁定依赖，`npm run dev` 启动。
- `npm test` 验证字速、备份、读稿时钟及标记位置；`npm run build` 生成 `dist`。
- `npm run test:e2e -- --project=edge` 使用 Windows 已安装的 Edge。Firefox 和 WebKit 项目的测试内核用 `npx playwright install firefox webkit` 安装。
- `npm run test:e2e -- --project=endurance` 运行 10 万字符 10 分钟的断网长稿测试。端到端检查之外，仍应在目标操作系统和浏览器上实测扩展屏布局与焦点切换。
- Windows 已连接扩展屏时，可用 PowerShell 执行 `$env:TELEPROMPTER_PHYSICAL='1'; npm run test:e2e -- --project=physical`。这会打开两个临时测试窗口，验证一块扩展屏的画面、全屏和主控焦点，测试结束后自动关闭。
- 在 GitHub Pages 等子路径下使用时，运行 `npm run build -- --base=/teleprompter/app/`，把 `dist` 内容发布到对应目录。构建产物含 `output/index.html`，静态托管可直接打开输出地址。

## 部署到现有 Nginx 服务器

1. 给 prompter.example.com 配置指向现有服务器的 DNS，配置对应 TLS 证书。按服务器证书和站点目录调整 `deploy/site.conf`；地址、系统目录或域名变化时同步调整发布脚本中的固定站点参数。
2. 将 Nginx 配置安装为独立虚拟主机。网页公开访问，服务器只处理静态页面和资源的 GET、HEAD 请求。请先确认现有主机名无冲突并通过 `nginx -t`。
3. 发布使用 `deploy/publish.sh`，输入静态 ZIP 和预期 SHA-256。BaoTa 若使用独立 Nginx 二进制，可用 `NGINX_BIN` 指定实际路径。脚本先建独立发布目录，再原子切换链接，检查两页及静态资源可公开读取且拒绝 POST，检查失败会恢复原链接。回滚使用 `--rollback`。
4. 从外网检查 HTTPS 和两个页面。导入文件在设备本机由浏览器读取和解析，提取的稿件存入当前浏览器配置文件的 IndexedDB。换设备时可以导出和导入工作区备份。

许可证见 LICENSE。排版与镜像沿用同项目 Windows 版的渲染行为，运行依赖由 lockfile 锁定。
