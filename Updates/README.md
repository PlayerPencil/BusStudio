# 工作台与专版更新

本版提供手动检查、签名校验和本地更新。无受信任配置时默认拒绝安装。工作台和每种专版使用不同的发布仓库，均只查 GitHub Latest 正式版。客户端只访问公开下载地址。私有产物使用本地清单，不在软件中保存 GitHub 令牌。此实现不会自行上传项目或客户数据。

## 部署信任根

在应用 EXE 目录受控分发 update-trust.json，确保普通用户不能随意替换公钥。此文件不能从待验证的更新目录直接取用。专版导出后单独部署本产品的公钥与仓库。repository 留空时只能本地更新。

~~~json
{"publicKey":"发布方提供的 Base64 编码 ECDSA SubjectPublicKeyInfo","repository":"owner/repository"}
~~~

签名密钥由发布方独立保管。将 Base64 编码的 PKCS#8 ECDSA 私钥通过受控环境注入 BUSSTUDIO_SIGNING_KEY。禁止在源码、应用或发布文件夹中存放私钥。脚本输出公钥，用于核对预先分发的信任根。配置文件和应用程序目录具有同等信任边界。

## 本地签名

使用 PowerShell 7.4+。工作台从干净的 .NET 自包含发布目录构建，版本应与 csproj 一致。输出目录必须尚不存在。专版只选独立模板文件，模板 id 与设备原值相同，ProductId 从现有 runtime.json 的 productId 字段取得，勿上传含现场参数的产品清单。

~~~powershell
./Updates/Sign.ps1 -Source ./publish -Version 0.3.0 -Output ./release-studio
./Updates/Sign.ps1 -Source ./profiles/battery.json -ProductId device-EXAMPLE -Version 1.1.0 -Output ./release-device
~~~

每个发布目录恰含 release.json、release.sig 和一个载荷文件（工作台 studio.bus 或专版 profile.json）。release.sig 是对清单原始字节的 ECDSA SHA-256 签名，载荷摘要在已签名清单内。不要修改清单、换行或载荷。菜单中选“否”打开本地 release.json 即可离线检查。仅接受三段数字版本的升级，按产品 ID、模式、最低引擎版本、签名和摘要验证。

## GitHub 发布

工作台的 .github/workflows/release.yml 仅手动触发。预先提交已编译 web 产物，配置受审批的 release 环境和 BUSSTUDIO_SIGNING_KEY 机密，限制可部署分支。工作流从根工程生成自包含程序并创建草稿。核对版本、产物、许可、依赖后由发布者人工发布。专版使用不同的产品仓库，将专版签名产物作为该仓库正式 Release 的附件。参见 [GitHub Releases](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases)。

## 安装与恢复

- 工作台在本机产品数据目录 versions 下暂存，经基础目录结构与容量检查后移动为版本号目录。运行中的版本不变，完成工作后关闭旧版并打开新目录中的 BusStudio.exe。保留旧版，启动原 EXE 即可回退。当前未实现自动切换、启动自检回滚或用户数据迁移；跨重大版本前请备份数据。
- 专版仅替换 runtime.json 中的 profile 和 profileVersion。保留 config、产品 ID 和本机设置。关闭重启生效。上一份清单保存在 runtime.json.previous，可从更新菜单恢复上一个模板；更新时安装目录需可写。若软件无法启动，关闭后由管理员核对同产品备份并恢复。专版运行引擎升级需重新交付。
- 更新前建议结束现场采集与控制。当前不自动联网、不读取私有仓库、不替换驱动。工作台载荷限 256 MiB，解包总量限 768 MiB，模板限 512 KiB。
- 本地验证覆盖临时测试密钥签名、错误产品和篡改签名拒绝、工作台新目录安装、专版模板替换及保留参数回退。未使用正式密钥、未访问实际发布仓库，GitHub Actions 需在授权后单独验收。
在项目根目录执行 `./Updates/Check.ps1` 可用临时测试密钥和虚拟文件重复这些本地测试。支持 -DotNet 指定 .NET 10 SDK 路径，-Work 指定临时测试位置。测试只验证更新流程，虚拟文件不能运行。

