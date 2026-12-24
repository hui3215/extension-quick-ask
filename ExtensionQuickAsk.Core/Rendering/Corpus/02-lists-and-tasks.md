# 列表缩进与任务列表测试

## 无序多级嵌套列表

- 一级列表项：核心架构分层
  - 二级列表项：归一化与安全检查
    - 三级列表项：链接白名单与协议拦截
    - 三级列表项：HTML 标签降级与软换行拼接
  - 二级列表项：Adaptive Card 编译器
- 一级列表项：长文本自动换行时应当保持悬挂缩进对齐，第二行起点应与第一行正文对齐，而不是回到最左侧符号下方。

## 有序列表与混用缩进

1. 建立基线与测试用例集
2. 实现分模块开关与安全链接白名单
   1. 校验 `http` / `https` / `mailto`
   2. 拦截 `javascript:` 与 `file:`
3. 实现 Fluent 代码卡片与渲染调试台
...
10. 验证多位数序号对齐表现
11. 全量回归并准备移除 WebView2

## 任务列表

- [x] M0：锁定 Mermaid v13.0.0 与配置白名单
- [x] M1：安全链接白名单与 Fluent 代码卡片
- [ ] M2：Markdig Adaptive Card 编译器
- [ ] M3：Direct2D + DirectWrite 绘图底座 v2

## 列表内嵌代码块

- 启动本地测试命令：

  ```powershell
  dotnet test ExtensionQuickAsk.Tests\ExtensionQuickAsk.Tests.csproj
  ```

- 确认所有 400+ 单元测试全部通过。
