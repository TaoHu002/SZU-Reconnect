# SZU Reconnect

深圳大学教学办公区有线校园网自动重连工具。适用于在 [net.szu.edu.cn](https://net.szu.edu.cn/) 登录的电脑，由个人开发，与学校无隶属关系。

## 下载

| 系统 | 版本 | 文件 | 使用说明 |
| --- | --- | --- | --- |
| Windows 10 / 11 x64 | 1.6.0 | [下载 SZUReconnect.exe](https://github.com/TaoHu002/SZU-Reconnect/releases/download/v1.6.0/SZUReconnect.exe) | [安装、升级与卸载](windows/README.md) |
| macOS 13+ (Apple 芯片 / Intel) | 1.6.0 测试版 | [下载 SZU-Reconnect-macOS-1.6.0.dmg](https://github.com/TaoHu002/SZU-Reconnect/releases/download/v1.6.0/SZU-Reconnect-macOS-1.6.0.dmg) | [安装与配置](macos/README.md) |

[全部发布文件和 SHA-256 校验值](https://github.com/TaoHu002/SZU-Reconnect/releases/tag/v1.6.0) · [下载两端离线界面预览](https://github.com/TaoHu002/SZU-Reconnect/releases/download/v1.6.0/SZU-Reconnect-Preview.html)

Windows 程序未做发布者签名。Mac 应用仅做本地签名，未经 Apple Developer ID 签名或公证，系统可能阻止打开。Mac 版仍处于实地验证阶段。

## 1.6.0 更新

两端均会复查校园认证、华为和 Apple 两处外网连接。确认未登录会尝试自动登录。临时失败按 5、10、20、40、60、120 分钟延长重试间隔。明确拒绝、验证码和限流会暂停提交。

| 功能 | Windows | macOS |
| --- | --- | --- |
| 连接概览 | 今日统计、按小时或最近 60 次查看 | 今日统计、24 小时趋势 |
| 检查记录 | 搜索、按时段筛选、诊断报告 | 最近 2,880 条、搜索及本地导出 |
| 远程自检 | UU 服务、连接及睡眠策略 | UU 应用识别、睡眠计时 |
| 原位更新 | 校验已发布程序和计划任务，保留配置 | 复用钥匙串和网卡，需授权，受签名和钥匙串权限影响 |

[查看本次更新说明](https://github.com/TaoHu002/SZU-Reconnect/releases/tag/v1.6.0) · [对比 1.5.1 与 1.6.0](https://github.com/TaoHu002/SZU-Reconnect/compare/macos-v1.5.1...v1.6.0)

## Mac 快速开始

1. 下载 DMG，打开磁盘映像，将 **SZU Reconnect** 拖到 **Applications（应用程序）**。
2. 推出磁盘映像，从“应用程序”启动。已安装 1.5.x 的用户请在连接概览点“保留配置更新后台”。首次安装请进入“连接设置”。先选择有线网卡，点击“立即检测”。
3. 确认认证页可访问后，再按需填写账号并选择“保存并启用”。若 macOS 无法验证开发者，请先核对来源和校验值，参阅 [Apple 的安全说明](https://support.apple.com/zh-cn/102445)。

Mac 版已在 GitHub macOS 运行器完成双架构构建、磁盘映像挂载和离线自检，尚未验证在深大网络环境中的安装、钥匙串授权及断线恢复。

![Mac 设置与后台状态，模拟数据](macos/docs/preview.png)

## Windows 快速开始

1. 用网线连接教学办公区校园网，确认浏览器能打开认证页。请在电脑旁完成首次配置。
2. 下载并运行 `SZUReconnect.exe`，选择接校园网的有线网卡，填写自己的账号和密码。如果已有支持的旧版本，选择原位升级即可保留配置。
3. 保存后查看连接概览。计划任务在开机后和每分钟运行，关闭窗口后仍会检查。再次打开程序即可查看历史。

![Windows 连接概览（模拟数据）](windows/docs/history.png)

### 认证在线但外网不通时

两端的**保护性重登**在全新安装时默认关闭。Windows 从 1.5.x 原位升级会保留开关，可在 **连接设置 → 当前配置** 中修改。Mac 可在连接概览单独修改开关并授权。[查看 Mac 触发条件](macos/README.md#保护性重登如何判断)。关闭后，校园网明确显示未登录时仍会自动登录。

1. **确认故障**　校园认证在线、两个外网站点连续至少 3 分钟每轮复查均超时，且最近 24 小时内有双站正常记录，后台才会进一步复核。
2. **尝试恢复**　当前凭据需要有成功登录记录。通过路由、流量、会话和其他站点等检查后，程序尝试注销本机，确认离线后重新登录。
3. **判断是否恢复**　同一次持续故障不会反复注销。所选网卡的校园认证和两个外网站点连续正常满 3 分钟后，才允许为新故障再次尝试。[查看等待恢复时的界面](windows/docs/cooldown.png)

**自动注销可能中断远程连接。** 若密码失效、需要验证码、VPN 限制联网或学校出口故障，可能需要现场恢复。程序不会关闭 VPN 或更改系统路由。请勿通过唯一的远程连接做断网测试。

## 源码与隐私

- [Windows 源码](windows/) 使用 C# 和 .NET Framework 4.8。在 `windows` 目录运行 `build.cmd` 可执行离线检查并构建程序。
- [macOS 源码](macos/) 使用 Objective-C 和 C。在装有 Xcode Command Line Tools 的 Mac 上进入 `macos` 目录，运行 `bash build.command`。
- 请只在本人管理的可信设备上使用获准的账号。反馈问题时，请勿附上密码、账号、带认证参数的链接或未脱敏的日志和截图。

