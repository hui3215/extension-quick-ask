# Mermaid 宽松模式报错样本集（12.1）

以下样本模拟大模型高频输出的 Mermaid 语法小错误，用于验收宽松模式修复规则 L1–L11。

## L1：节点标签含括号未加引号

```mermaid
flowchart TD
    A[调用 parse(input)] --> B[返回 Result<T>]
```

## L2：使用保留字 `end` 作为节点 ID

```mermaid
flowchart LR
    start[开始] --> process[处理] --> end[结束]
```

## L3：节点 ID 以 o/x 开头紧贴连线被误认成标记

```mermaid
flowchart LR
    A---oOrder --> B---xExport
```

## L4：非标准连线写法 `-->|label|>` 与单箭头 `->`

```mermaid
flowchart TD
    A -> B -->|通过|> C
```

## L5：语法位置误用中文全角标点与箭头

```mermaid
flowchart LR
    A【输入】 → B（处理）；
    B → C【输出】
```

## L6 + L7 + L8：重复 mermaid 头、未闭合 `<br>`、缺少 `end`

```mermaid
mermaid
flowchart TD
    subgraph 渲染管线
        A[第一行<br>第二行] --> B[输出 PNG]
```

## L9 + L11：非标准首行声明与序列图错写箭头

```mermaid
sequence
    Alice -->>> Bob: 你好
    Bob ->>> Alice: 收到
```
