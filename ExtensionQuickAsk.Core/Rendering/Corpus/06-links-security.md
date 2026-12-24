# 链接安全白名单测试（12.2）

## 允许的安全链接

- HTTPS 链接：[Microsoft Learn](https://learn.microsoft.com/windows/powertoys/)
- HTTP 链接：[Example HTTP](http://example.com/docs)
- 裸域名自动链接：访问 www.example.com/guide 获取更多信息
- 邮件链接（应剥离 query 参数）：[联系支持](mailto:support@example.com?subject=Hi&body=secret&attachment=c:/a.txt)

## 必须拦截并降级为纯文本的危险链接

- JS 协议：[点击抽奖](javascript:alert(1))
- 大小写混写：[混写脚本](JaVaScRiPt:alert(2))
- 百分比编码绕过：[编码绕过](java%73cript:alert(3))
- VBScript：[旧脚本](vbscript:msgbox(1))
- Data URI：[内嵌页面](data:text/html,<script>alert(4)</script>)
- 本地文件执行：[运行命令](file:///C:/Windows/System32/cmd.exe)
- 系统协议：[系统设置](ms-settings:windowsupdate)
- 尖括号危险链接：<javascript:void(0)> 与 <file:///C:/Windows/win.ini>
- 相对路径：[相对跳转](/admin/delete)

## 代码块与图片不受链接白名单误伤

```text
javascript:alert("inside code block must stay verbatim")
file:///C:/sample.txt
```

行内代码中的 `javascript:alert(0)` 也必须原样保留。
