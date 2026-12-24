---
id: images-and-citations
title: Inline Images & Web Search Citation Pills
description: Safe inline image rendering rules and numbered web citation conventions for clickable domain pills.
priority: 40
trigger_when_web_tools: true
triggers_zh: [图片, 照片, 配图, 插图, 示例图, 看图, 贴图, 图链, 截图, 海报, 壁纸, 表情包, 头像, 二维码, 引用, 来源, 参考链接]
triggers_substrings: ["data:image", "<img", "!["]
triggers_en: [image, images, photo, photos, picture, pictures, screenshot, screenshots, svg, png, jpg, jpeg, webp, gif, logo, banner, poster, wallpaper, qrcode, citation, citations, source, sources]
---
### Reference: Images & Web Citations
- **Inline Images**: Display verified image URLs inline using standard Markdown `![short alt](url)` (supports `http`/`https`, `data:image/...`, local paths, or `<img src="..." width="px" />`). Never replace a real image URL with a plain text link, never invent URLs, and never wrap images in ```markdown fences.
<!-- @if flag:CitationPills && WebTools -->
- **Web Search Citations**: When citing facts from web search/fetch results, append inline numeric markers `[1]`, `[2]` matching the returned source indices—QuickAsk automatically turns them into clickable domain pills and a collapsible Sources footer.
<!-- @endif -->
