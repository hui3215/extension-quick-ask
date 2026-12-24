# 思考过程与联网引用来源测试（12.3 / 12.4）

> **思考过程（样例）**
>
> 1. 先核对 PowerToys Command Palette 的 Adaptive Card 宿主版本（1.5）。
> 2. 确认 `RichTextBlock` 不会二次解析 Markdown 标记。
> 3. 检查 Fluent 2 语义色在深色与浅色主题下的对比度。
> 4. 校验所有外链均通过 http / https / mailto 白名单。

PowerToys Command Palette 扩展采用独立的进程外 COM 架构[1]，通过 `MarkdownContent` 与 Adaptive Card 1.5 组合呈现对话内容[1][2]。图片资源支持本地文件协议与尺寸提示参数【3】，且可通过 [Microsoft Learn 文档](https://learn.microsoft.com/windows/powertoys/command-palette/overview) 查阅完整 API[^2]。越界编号[99]应保持原样不误转换。
