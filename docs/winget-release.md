# MSIX 打包、GitHub Release 与 WinGet 发布指南

PowerToys Command Palette (`Microsoft.CommandPalette`) 通过 Windows `AppExtensionCatalog("com.microsoft.commandpalette")` 发现扩展，因此扩展必须以 **MSIX** 形态分发与注册（仅写 `HKCU\SOFTWARE\Classes\CLSID` 的非打包 EXE 不会被 Command Palette 扫描加载）。

---

## 核心配置一览

| 字段 | 值 |
| :--- | :--- |
| **GitHub 仓库** | `https://github.com/hui3215/extension-quick-ask` |
| **PackageIdentifier** | `Springhui.ExtensionQuickAsk` |
| **Publisher** | `CN=Springhui`（使用正式签名证书时可通过 `MSIX_PUBLISHER` 变量同步） |
| **PackageName** | `AI Chat (QuickAsk)` |
| **License** | `MIT` |
| **COM CLSID** | `{2e000230-1d0d-4623-afde-c2aafade4d6c}` |
| **AppExtension 契约** | `com.microsoft.commandpalette` |
| **发现标签（WinGet 必填）** | `windows-commandpalette-extension` |
| **运行时依赖** | 自包含 `.NET 10` 运行时，不依赖 `Microsoft.WindowsAppRuntime` 外部框架包 |

---

## 第一步：本地或 CI 构建 MSIX 发布包

推送四段式版本标签（例如 `0.2.0.0`）或在 GitHub Actions 手动运行 **Release Extension** 工作流后，流水线会自动：

1. 运行全量单元测试；
2. 调用 `ExtensionQuickAsk\build-msix.ps1` 构建自包含 `win-x64` 与 `win-arm64` `.msix` 安装包并校验包内资源；
3. 对 `.msix` 进行 SHA-256 代码签名：
   - **若配置了仓库 Secret `MSIX_CERT_BASE64`（与 `MSIX_CERT_PASSWORD`，可选变量 `MSIX_PUBLISHER` / `MSIX_TIMESTAMP_URL`）**：使用受信任代码签名证书签名；
   - **若未配置上述 Secret**：自动生成匹配 `Publisher` 的自签名证书签名，并一并导出公钥 `ExtensionQuickAsk.cer` 与一键安装脚本 `Install-ExtensionQuickAsk.ps1`；
4. 自动生成 `SHA256SUMS.txt` 并发布至 GitHub Release：
   - `ExtensionQuickAsk-<version>-x64.msix`
   - `ExtensionQuickAsk-<version>-arm64.msix`
   - `ExtensionQuickAsk.cer`
   - `Install-ExtensionQuickAsk.ps1`
   - `SHA256SUMS.txt`

> [!TIP]
> 在本地打包与签名：
> ```powershell
> .\ExtensionQuickAsk\build-msix.ps1 -Version "0.2.0.0" -Platforms @("x64", "arm64")
> ```

---

## 第二步：本机安装与验收

下载同版本的 `.msix`、`ExtensionQuickAsk.cer` 与 `Install-ExtensionQuickAsk.ps1` 到同一目录，执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\Install-ExtensionQuickAsk.ps1
```

验证步骤：
1. 检查包是否注册成功：
   ```powershell
   Get-AppxPackage -Name "ExtensionQuickAsk"
   ```
2. 呼出 **PowerToys Command Palette**，输入并执行 **`Reload`**（`Reload Command Palette extensions`），确认 **AI Chat（快捷 AI 对话）** 立即出现。
3. 如需卸载，可在「Windows 设置 → 应用 → 已安装的应用」卸载，或执行：
   ```powershell
   Get-AppxPackage -Name "ExtensionQuickAsk" | Remove-AppxPackage
   ```

---

## 第三步：提交到 WinGet 或 Microsoft Store

> [!IMPORTANT]
> `microsoft/winget-pkgs` 要求 `.msix` 必须由**受信任的公网 CA 证书**签名（例如 SignPath Foundation 免费开源代码签名或 Azure Trusted Signing），不接受自签名 `.msix`。若暂无商业/开源代码签名证书，可优先通过 **Microsoft Store**（个人开发者免费注册，微软自动签名）分发，或通过 GitHub Release + `Install-ExtensionQuickAsk.ps1` 安装。

当配置了受信任代码签名证书（`MSIX_CERT_BASE64`）并发布后，可使用 `wingetcreate` 生成 MSIX 清单：

```powershell
wingetcreate new `
  "https://github.com/hui3215/extension-quick-ask/releases/download/0.2.0.0/ExtensionQuickAsk-0.2.0.0-x64.msix" `
  "https://github.com/hui3215/extension-quick-ask/releases/download/0.2.0.0/ExtensionQuickAsk-0.2.0.0-arm64.msix"
```

在生成的 `.locale.*.yaml` 文件中务必添加 Command Palette 发现标签：

```yaml
Tags:
- windows-commandpalette-extension
- powertoys
- command-palette
- ai
- chat
```

完成首次提交后，配置仓库 Secret `WINGET_PAT` 即可由 [`.github/workflows/update-winget.yml`](../.github/workflows/update-winget.yml) 在每次 Release 时自动更新 WinGet 清单。
