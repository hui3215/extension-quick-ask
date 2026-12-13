# MSIX 打包、GitHub Release 与 WinGet 发布指南

PowerToys Command Palette (`Microsoft.CommandPalette`) 通过 Windows `AppExtensionCatalog("com.microsoft.commandpalette")` 发现扩展，因此扩展必须以 **MSIX** 形态分发与注册（仅写 `HKCU\SOFTWARE\Classes\CLSID` 的非打包 EXE 不会被 Command Palette 扫描加载）。

---

## 核心配置一览

| 字段 | 值 |
| :--- | :--- |
| **GitHub 仓库** | `https://github.com/hui3215/extension-quick-ask` |
| **PackageIdentifier** | `Springhui.ExtensionQuickAsk` |
| **Package/Identity/Name** | `Springhui.AIChatQuickAsk` |
| **Publisher** | `CN=C08B8E49-F57E-41CD-A094-23C12639A478`（Microsoft Store 分配；外部签名可通过 `MSIX_PUBLISHER` 覆盖） |
| **PublisherDisplayName** | `Springhui` |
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
   Get-AppxPackage -Name "Springhui.AIChatQuickAsk"
   ```
2. 呼出 **PowerToys Command Palette**，输入并执行 **`Reload`**（`Reload Command Palette extensions`），确认 **AI Chat（快捷 AI 对话）** 立即出现。
3. 如需卸载，可在「Windows 设置 → 应用 → 已安装的应用」卸载，或执行：
   ```powershell
   Get-AppxPackage -Name "Springhui.AIChatQuickAsk" | Remove-AppxPackage
   ```

---

## 第三步：提交到 Microsoft Store（推荐）或 WinGet

`build-msix.ps1` 在打包时会自动生成一个**未签名的多架构合包**（包含 `x64` 与 `arm64`），直接用于 Partner Center 提审：

- `ExtensionQuickAsk\bin\Release\msix\Springhui.AIChatQuickAsk-<version>-Store.msixbundle`

### Microsoft Store 提审要点
1. **版本号**：第 4 段必须为 `0`（例如 `0.2.0.0`、`0.2.1.0`，微软商店保留末位）。
2. **安装包上传**：在 Partner Center → **Packages** 直接上传 `Springhui.AIChatQuickAsk-<version>-Store.msixbundle`（无需商业证书签名，微软审核通过后会自动用官方商店证书签名）。
3. **商店图标**：可直接上传 `ExtensionQuickAsk\Assets\Square150x150Logo.scale-200.png`（`300x300` PNG）作为应用徽标。
4. **`runFullTrust` 权限说明与测试备注（Submission options → Notes for certification）**：
   - 明确说明本应用是 **Microsoft PowerToys Command Palette 扩展**（声明了 `com.microsoft.commandpalette` 契约与 `AppListEntry="none"`，不提供独立开始菜单窗口）。
   - 说明为什么需要 `runFullTrust`：作为进程外 COM Server 运行，需要访问本地 SQLite 对话数据库、Windows DPAPI 密钥加密与本地无头 WebView2 Mermaid 渲染。
   - 提供测试步骤：安装 Microsoft PowerToys 并启用 Command Palette → 安装本扩展 → 呼出 Command Palette 执行 `Reload` → 打开 `AI Chat` 即可验证。
5. **自动进入 WinGet**：上架 Microsoft Store 后，应用会自动出现在 WinGet 的 `msstore` 源中，且可向 [microsoft/CmdPal-Extensions](https://github.com/microsoft/CmdPal-Extensions) 提 PR 登记进 Command Palette 官方扩展画廊。

---

### 可选：通过公网代码签名证书提交至 `microsoft/winget-pkgs`

> [!IMPORTANT]
> `microsoft/winget-pkgs` 要求 `.msix` 必须由**受信任的公网 CA 证书**签名（例如 SignPath Foundation 免费开源代码签名或 Azure Trusted Signing），不接受自签名 `.msix`。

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
