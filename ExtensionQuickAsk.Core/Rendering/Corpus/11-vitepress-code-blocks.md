# VitePress Mac 原生代码块与代码组（纯 Adaptive Card 1.5）

本测试样本完整覆盖 `https://vitepress.yiov.top/style` 中的全部代码块功能，采用 100% 纯原生 Adaptive Card 1.5 元素树（零 Canvas、零图片正文），所有代码文本均可直接鼠标跨行划选且不携带左侧行号。

---

## 1. Mac 风格单代码块（默认开启行号与竖线分隔）

```sh
# 安装 VitePress 与常用依赖
pnpm add -D vitepress
pnpm vitepress init
```

### 禁用行号（`:no-line-numbers`）

```sh:no-line-numbers
# 使用 :no-line-numbers 隐藏左侧行号列与竖线
pnpm run docs:dev
```

---

## 2. 行高亮（`{3,8-9}` 与 `// [!code hl]`）

```ts{3,8-9}
import { defineConfig } from 'vitepress'

export default defineConfig({
  title: 'VitePress Style',
  description: 'Pure Native Adaptive Card Mac Code Block',
  markdown: {
    lineNumbers: true, // [!code hl]
    theme: {
      light: 'github-light',
      dark: 'github-dark',
    },
  },
})
```

---

## 3. 行聚焦（`// [!code focus]` 与 `// [!code focus:2]`）

未聚焦行以 `isSubtle` 柔化淡出以突出核心代码逻辑，同时全部代码依然可直接跨行鼠标划选：

```ts
export function buildVitePressCard(source: string) {
  const normalized = source.replace(/\r\n/g, '\n')
  const doc = parseVitePressFence(normalized) // [!code focus]
  const bands = groupLinesIntoBands(doc.lines)

  // [!code focus:2]
  const payload = buildNativeAdaptiveCard(doc, bands)
  return payload
}
```

---

## 4. 差异对比与警告 / 错误行（`++` / `--` / `warning` / `error`）

```ts
export function connectEndpoint(url: string) {
  const timeoutMs = 5000 // [!code --]
  const timeoutMs = 15000 // [!code ++]
  if (url.startsWith('http://')) { // [!code warning]
    console.warn('Plain HTTP is deprecated')
  }
  if (!url) { // [!code error]
    throw new Error('Endpoint URL is required')
  }
  return fetch(url)
}
```

---

## 5. 带标题栏与文件类型徽章的代码块（`[marker.css]` / `[config.mts]`）

```css [marker.css]
/* VitePress 自定义代码块标题栏样式 */
.vp-code-block-title-bar {
  display: flex;
  align-items: center;
  height: 48px;
  font-weight: 700;
  border-bottom: 1px solid var(--vp-c-divider);
}
```

```ts [config.mts]
import { defineConfig } from 'vitepress'

export default defineConfig({
  lang: 'zh-CN',
  markdown: {
    lineNumbers: true,
  },
})
```

---

## 6. 多标签代码组（`::: code-group` 原地切换 + `md:img`）

::: code-group

```sh [pnpm]
pnpm add -D vitepress
pnpm run docs:dev
```

```sh [yarn]
yarn add -D vitepress
yarn docs:dev
```

```sh [npm]
npm install -D vitepress
npm run docs:dev
```

```md:img [cmd 控制台]
![Console Output Preview](https://vitepress.yiov.top/logo.png)
```

:::

---

## 7. 超长代码原生折叠（超过 24 行，点击原地展开）

```csharp
using System;
using System.Collections.Generic;

namespace ExtensionQuickAsk.Demo;

public sealed class NativeCodeMetrics
{
    public const int DefaultCollapseThreshold = 24;
    public const string CardStyle = "emphasis";
    public const bool ShowLineNumbersByDefault = true;
    public const bool UsesDirect2DCanvas = false;

    public static IReadOnlyList<string> BuildSemanticRoles()
    {
        var roles = new List<string>
        {
            "accent",
            "good",
            "warning",
            "attention",
            "default",
            "isSubtle",
            "italic",
        };

        // Line 26+ verifies native Action.ToggleVisibility expand and direct drag selection
        roles.Add("bleed");
        roles.Add("roundedCorners");
        roles.Add("showBorder");
        return roles;
    }
}
```
