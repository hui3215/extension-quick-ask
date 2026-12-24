# 数学公式分隔符与排版测试

## 模型常见的 LaTeX 分隔符转换

行内公式：设学习率为 \(\alpha = 10^{-3}\)，误差满足 \(|e_i| \le \epsilon\)，其中 \(\beta_1 \neq \beta_2\) 且 \(x^2 + y^2 = r^2\)，比例为 \(\frac{a}{b}\)。

复杂行内公式（Unicode 无法完整表达时回退）：\(\int_0^\infty e^{-x^2}\,dx = \frac{\sqrt{\pi}}{2}\)。

## 块级公式（`\[ ... \]` 统一为 `$$`）

\[
\operatorname{Attention}(Q, K, V) = \operatorname{softmax}\left(\frac{Q K^T}{\sqrt{d_k}}\right) V
\]

## 多行对齐、分段函数、矩阵与中文文本（CSharpMath PoC 必测）

$$
\begin{aligned}
f(x) &= \begin{cases}
x^2 + 1, & x \ge 0 \\
-x, & x < 0
\end{cases} \\
\text{其中 } x &\in \mathbb{R}, \quad \boldsymbol{A} = \begin{pmatrix} 1 & 2 \\ 3 & 4 \end{pmatrix}
\end{aligned}
$$

$$
\underbrace{a + b + \cdots + z}_{26 \text{ 个变量}} = \sum_{k=1}^{n} x_k
$$
