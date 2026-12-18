## 德芙截图工具 1.1.1

修复旧版安装或卸载时报错 **2228** 的问题。已安装旧版的用户，先从托盘退出程序，然后双击相同位数的安装包即可升级。无需先卸载，无需手动清理注册表。

| Windows 系统 | 安装包 | 免安装版 |
| --- | --- | --- |
| 64 位 | [下载 x64 安装包](https://github.com/a1010779477/DefuSnap/releases/download/v1.1.1/DefuSnap-1.1.1-x64-Setup.exe) | [下载 x64 免安装版](https://github.com/a1010779477/DefuSnap/releases/download/v1.1.1/DefuSnap.exe) |
| 32 位 | [下载 x86 安装包](https://github.com/a1010779477/DefuSnap/releases/download/v1.1.1/DefuSnap-1.1.1-x86-Setup.exe) | [下载 x86 免安装版](https://github.com/a1010779477/DefuSnap/releases/download/v1.1.1/DefuSnap-x86.exe) |

- 支持从 1.0.1 x64、1.1.0 x64、1.1.0 x86 覆盖升级，保留历史截图、设置、贴画和启动状态。跨位数安装会各自保留。
- 支持离线安装。移除受影响的旧版后，如果新版安装失败，会尝试恢复旧版程序。
- 从 Windows 应用列表卸载时，保留个人数据，仅清理指向当前安装位置的开机启动项。
- 两种架构均已在 64 位 Windows 上通过隔离安装、修复、升级和卸载测试。尚未在原生 32 位 Windows 上实测。

需要 .NET Framework 4.8。安装程序尚未数字签名，可使用附件中的 `SHA256SUMS.txt` 核对下载文件。

