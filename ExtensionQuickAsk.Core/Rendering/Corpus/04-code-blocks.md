# Fluent 代码块与语法高亮测试

## C# 代码（含注释、文档标签、特性、数字、字符串、插值）

```csharp
/// <summary>Compute fluent code card metrics.</summary>
// TODO: verify VS 2022 semantic colors in light & dark themes
[Serializable]
public sealed class CodeSample
{
    public static string Format(int count, string name)
    {
        var label = $"Items: {count} -> \"{name}\"\n";
        return count > 0 ? label : "empty";
    }
}
```

## TypeScript 模板字符串注入安全测试

```typescript
const user = { name: "Ada" };
const greeting = `Hello ${user.name}, total = ${1 + 2}!`;
console.log(greeting);
```

## Diff 增删高亮

```diff
@@ -1,3 +1,3 @@
 public string Theme => "Fluent";
-public bool UseBoldKeywords => true;
+public bool UseBoldKeywords => false;
```

## 无语言标记（自动检测 JSON）

```
{
  "engine": "native",
  "version": "13.0.0",
  "fluent": true
}
```

## 显式纯文本（禁用自动检测）

```text
SELECT * FROM users WHERE active = 1;
```

## 长代码块（36 行，测试 Fluent 折叠展开）

```python
from dataclasses import dataclass
from typing import Iterable


@dataclass(frozen=True)
class Point:
    x: float
    y: float


def compute_bounds(points: Iterable[Point]) -> tuple[float, float, float, float]:
    xs: list[float] = []
    ys: list[float] = []
    for p in points:
        xs.append(p.x)
        ys.append(p.y)
    if not xs:
        return (0.0, 0.0, 0.0, 0.0)
    min_x = min(xs)
    max_x = max(xs)
    min_y = min(ys)
    max_y = max(ys)
    return (min_x, min_y, max_x - min_x, max_y - min_y)


def scale_points(points: list[Point], factor: float) -> list[Point]:
    result: list[Point] = []
    for index, point in enumerate(points):
        nx = round(point.x * factor, 4)
        ny = round(point.y * factor, 4)
        result.append(Point(nx, ny))
    return result


if __name__ == "__main__":
    sample = [Point(1.0, 2.0), Point(3.5, 4.5), Point(-2.0, 8.0)]
    print("bounds:", compute_bounds(sample))
    print("scaled:", scale_points(sample, 2.0))
```
