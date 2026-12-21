# BusStudio

- 保留 .NET、WebView2、Vue 架构。设备协议、型号限值、地址与界面放在独立设备目录，禁止向宿主、内置示例或测试加入厂商设备分支。硬件适配器和标准协议属于通用基础设施。
- 每次主程序升级都检查 skills/busstudio-device 的 SDK 契约、界面指导、验证脚本、示例。接口改变时同步更新，保留旧版迁移说明。更新 examples/sdk-meter 后同步 references/meter。
- 用 PowerShell 7 运行 skills/Sync.ps1。版本或相关源码变更时，核对文档并通过协议测试、亮暗预览后运行 ./skills/Sync.ps1 -Review 并提交 contract.json。禁止盲目刷新记录。首次安装加 -Install，本地 build.ps1 验证后同步已管理的本机 Skill。
- 变更前端须重新打包 web，发布前执行自测与冒烟测试。默认离线，不操作真实硬件，不替用户导入或发布。
