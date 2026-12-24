# Mermaid 核心图族官方语法样本

## Flowchart（含子图与样式）

```mermaid
flowchart TD
    subgraph Pipeline["原生渲染管线"]
        A["Markdown 输入"] --> B["归一化与安全检查"]
        B --> C{"块类型分流"}
    end
    C -->|正文| D["Adaptive Card"]
    C -->|代码| E["Fluent 代码卡片"]
    C -->|图表| F["Direct2D Canvas"]
    classDef accent fill:#0078D4,color:#fff,stroke:#005A9E
    class F accent
```

## Sequence Diagram

```mermaid
sequenceDiagram
    autonumber
    participant U as User
    participant E as Extension
    participant P as CmdPal
    U->>E: 发送提问
    activate E
    E-->>P: 流式 MarkdownContent
    alt 生成完成
        E->>P: 冻结为 Fluent Adaptive Card
    else 发生异常
        E->>P: 错误提示卡片
    end
    deactivate E
```

## Class Diagram

```mermaid
classDiagram
    class IChartCanvas {
        <<interface>>
        +Clear(color)
        +EncodePng() byte[]
    }
    class IDiagramCanvas {
        <<interface>>
        +FillPath(path, color)
        +DrawTextLayout(text, maxWidth)
    }
    IChartCanvas <|-- IDiagramCanvas
```

## State Diagram v2

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Streaming: SendPrompt
    Streaming --> Frozen: BlockClosed
    Frozen --> Streaming: NextBlock
    Streaming --> Completed: Done
    Completed --> [*]
```

## ER Diagram

```mermaid
erDiagram
    SESSION ||--o{ MESSAGE : contains
    MESSAGE ||--o{ ATTACHMENT : includes
    SESSION {
        string id PK
        string title
    }
```

## Pie & GitGraph

```mermaid
pie showData
    title 图表类型占比
    "Flowchart" : 45
    "Sequence" : 25
    "Class/ER" : 18
    "Other" : 12
```

```mermaid
gitGraph
    commit id: "M0"
    branch feat/fluent
    commit id: "M1"
    checkout main
    merge feat/fluent tag: "v0.5"
```

## ZenUML（H 族）

```mermaid
zenuml
    @Actor User
    @Boundary CmdPal
    User->CmdPal.ask(prompt) {
      if (cached) {
        return response
      }
    }
```
