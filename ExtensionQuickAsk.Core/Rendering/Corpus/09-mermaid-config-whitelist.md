# Mermaid 配置指令白名单测试（12.5）

## Frontmatter YAML 配置（混合允许项与拒绝项）

```mermaid
---
title: 白名单过滤测试
config:
  layout: elk
  look: handDrawn
  theme: forest
  securityLevel: loose
  fontFamily: Comic Sans MS
  maxTextSize: 9999999
  themeVariables:
    primaryColor: "#0078D4"
    fontSize: 14
    invalidColor: "expression(alert(1))"
  flowchart:
    curve: basis
    nodeSpacing: 48
    rankSpacing: 60
    htmlLabels: false
---
flowchart LR
    A --> B --> C
```

## `%%{init}%%` 宽松 JSON 配置（单引号与末尾逗号）

```mermaid
%%{init: {'theme': 'dark', 'securityLevel': 'antiscript', 'themeVariables': {'primaryColor': 'rgb(0, 120, 212)', 'fontSize': 99,}, 'sequence': {'showSequenceNumbers': true, 'mirrorActors': false,}}}%%
sequenceDiagram
    A->>B: Ping
    B-->>A: Pong
```
