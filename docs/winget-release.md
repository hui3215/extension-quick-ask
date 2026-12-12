# WinGet 发布与维护指南

本文档基于微软官方《[将命令面板扩展发布到 WinGet](https://learn.microsoft.com/zh-cn/windows/powertoys/command-palette/publish-extension-winget)》指南，已针对 **AI Chat (QuickAsk)**（`Springhui.ExtensionQuickAsk`）完成参数定制。

---

## 核心配置一览

| 字段 | 值 |
| :--- | :--- |
| **GitHub 仓库** | `https://github.com/hui3215/extension-quick-ask` |
| **PackageIdentifier** | `Springhui.ExtensionQuickAsk` |
| **Publisher** | `Springhui` |
| **PackageName** | `AI Chat (QuickAsk)` |
| **License** | `MIT` |
| **LicenseUrl** | `https://github.com/hui3215/extension-quick-ask/blob/main/LICENSE` |
| **COM CLSID** | `{2e000230-1d0d-4623-afde-c2aafade4d6c}` |
| **发现标签（必填）** | `windows-commandpalette-extension` |
| **WindowsAppSDK 依赖** | 本扩展不引用 `Microsoft.WindowsAppSDK` 运行时，因此 `.installer.yaml` 无需额外声明 `Microsoft.WindowsAppRuntime` 依赖 |

---

## 第一步：生成 GitHub Release 安装包

推送版本标签（例如 `0.1.0.0`）或在 GitHub Actions 手动运行 **Release Extension** 工作流后，流水线会自动：

1. 运行全量单元测试；
2. 以方案 A 非打包模式（`-p:WindowsPackageType=None`）分别发布 `win-x64` 与 `win-arm64` 自包含构建；
3. 使用 Inno Setup 6 编译双架构安装程序并生成 `SHA256SUMS.txt`；
4. 自动发布到 GitHub Release，产出以下资产：
   - `ExtensionQuickAsk-Setup-0.1.0.0-x64.exe`
   - `ExtensionQuickAsk-Setup-0.1.0.0-arm64.exe`
   - `SHA256SUMS.txt`

> [!TIP]
> 如需在本地构建安装包，请先安装 [Inno Setup 6](https://jrsoftware.org/isdl.php)，然后在 `ExtensionQuickAsk/` 目录下执行：
> ```powershell
> .\build-exe.ps1 -Version "0.1.0.0"
> ```

---

## 第二步：本地验证安装包（强烈建议）

提交到 WinGet 之前，请先从 GitHub Release 下载 `ExtensionQuickAsk-Setup-0.1.0.0-x64.exe` 并在本机完成安装/卸载验证：

1. 运行安装程序，检查注册表是否正确写入：
   ```powershell
   Get-ItemProperty "HKCU:\SOFTWARE\Classes\CLSID\{2e000230-1d0d-4623-afde-c2aafade4d6c}\LocalServer32"
   ```
   默认值应为 `"<安装目录>\ExtensionQuickAsk.exe" -RegisterProcessAsComServer`。
2. 呼出 PowerToys Command Palette 并执行 `Reload`（重新加载扩展），确认扩展可正常加载与对话。
3. 在「设置 → 应用 → 已安装的应用」卸载扩展，确认上述 CLSID 注册表项与安装目录均被干净清理。

---

## 第三步：首次手动提交到 WinGet（仅首版需要）

> [!IMPORTANT]
> 按微软官方文档要求，**首个 WinGet 版本必须使用 `wingetcreate new` 手动交互式提交**，不能直接使用自动更新工作流。

### 1. 安装前置工具

```powershell
winget install Microsoft.WingetCreate
winget install GitHub.cli
wingetcreate --version
```

### 2. 生成并提交初始清单

等待 GitHub Actions 完成 `0.1.0.0` Release 后，在 PowerShell 中执行：

```powershell
wingetcreate new `
  "https://github.com/hui3215/extension-quick-ask/releases/download/0.1.0.0/ExtensionQuickAsk-Setup-0.1.0.0-x64.exe|x64" `
  "https://github.com/hui3215/extension-quick-ask/releases/download/0.1.0.0/ExtensionQuickAsk-Setup-0.1.0.0-arm64.exe|arm64"
```

交互提示推荐填写值：

| 提示项 | 推荐值 |
| :--- | :--- |
| **PackageIdentifier** | `Springhui.ExtensionQuickAsk` |
| **PackageVersion** | `0.1.0.0` |
| **PackageLocale** | `en-US` |
| **Publisher** | `Springhui` |
| **PackageName** | `AI Chat (QuickAsk)` |
| **License** | `MIT` |
| **ShortDescription** | `Keyboard-first multi-model streaming AI chat extension for PowerToys Command Palette.` |

### 3. 添加必填的 Command Palette 发现标签（关键！）

> [!CAUTION]
> **没有 `windows-commandpalette-extension` 标签时，Command Palette 内置的 Search WinGet / 扩展发现将无法检索到本扩展。**

在 `wingetcreate` 生成的每一个 `.locale.*.yaml` 文件（例如 `Springhui.ExtensionQuickAsk.locale.en-US.yaml`）中，务必补充 `Tags` 字段（同时建议补充 `PackageUrl` 与 `LicenseUrl`）：

```yaml
PackageUrl: https://github.com/hui3215/extension-quick-ask
License: MIT
LicenseUrl: https://github.com/hui3215/extension-quick-ask/blob/main/LICENSE
Tags:
- windows-commandpalette-extension
- powertoys
- command-palette
- ai
- chat
```

如在提交 PR 前先本地保存清单，可用以下命令验证清单合规性后再提交：

```powershell
winget validate --manifest .\manifests\s\Springhui\ExtensionQuickAsk\0.1.0.0
wingetcreate submit .\manifests\s\Springhui\ExtensionQuickAsk\0.1.0.0
```

等待 `microsoft/winget-pkgs` 审核合并后，用户即可直接执行：

```powershell
winget install Springhui.ExtensionQuickAsk
```

---

## 第四步：后续版本自动化更新

首版 PR 在 `microsoft/winget-pkgs` 合并通过后，可启用 [`.github/workflows/update-winget.yml`](../.github/workflows/update-winget.yml) 自动化更新：

1. 前往 GitHub Personal Access Tokens 创建一个具备 **`public_repo`** 权限的 Classic PAT（或对 Fork 的 `winget-pkgs` 具备 PR 权限的 Fine-grained Token）。
2. 在本仓库 **Settings → Secrets and variables → Actions → New repository secret** 中新增：
   - Name: `WINGET_PAT`
   - Secret: 粘贴上一步生成的 PAT
3. 以后发布新版本（如 `0.2.0.0`）时：
   1. 更新 `ExtensionQuickAsk/ExtensionQuickAsk.csproj` 与 `ExtensionQuickAsk/Package.appxmanifest` 中的版本号；
   2. 提交并打新标签：`git tag -a 0.2.0.0 -m "Release 0.2.0.0" && git push origin main 0.2.0.0`；
   3. `Release Extension` 自动构建并发布新 Release 后，在 GitHub Actions 手动点击 **Update WinGet Manifest → Run workflow**（留空即自动读取最新 Release）即可自动向 `microsoft/winget-pkgs` 发起更新 PR。
   > 注：由于 GitHub Actions 安全机制限制，默认 `GITHUB_TOKEN` 创建的 Release 不会连锁触发 `on: release` 工作流，因此推荐发布完成后手动一键运行 `Update WinGet Manifest`。

---

## 可选：加入 PowerToys Command Palette 官方扩展图库

当 `Springhui.ExtensionQuickAsk` 在 WinGet 正式上线后，还可以参考 [microsoft/CmdPal-Extensions](https://github.com/microsoft/CmdPal-Extensions) 提交扩展元数据，使扩展展示在 Command Palette 官方精选图库中。
