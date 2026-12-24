# ChatGPT 版式与中文正文测试

这是一个包含中英文混排的标准段落，用来验证行距、字重和留白。
相邻的中文软换行应当直接拼接而不会多出一个空格，
English soft line breaks should join with a single space,
而中文与 English 混排换行时应当保留合理间隔。

## 二级标题（无底部分隔线）

这里演示常见行内样式：**粗体强调**、*斜体提示*、~~删除线文本~~，以及行内代码 `const ratio = a / b;` 与特殊字符 `a*b*c`（不能被 TextBlock 二次误解析为斜体）。

### 三级标题与 HTML 标签降级

按下 <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>T</kbd> 可以切换思考过程。化学式 H<sub>2</sub>O 与面积公式 m<sup>2</sup> 应清晰可读。<br/>强制换行后的新行文本。

<details>
<summary>点击查看展开说明（HTML details 降级）</summary>
这段内容在不支持原生折叠的 Markdown 路径下会被展开为加粗标题与正文。
</details>

---

> 这是一段引用块，用于验证左侧竖线与缩进层次。
>
> > 嵌套引用块用于验证多级缩进表现。

普通段落收尾，验证分隔线与引用块之后的段间距。
