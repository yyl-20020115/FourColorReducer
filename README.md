# FourColorReducer

`FourColorReducer` 是一个用于研究与验证四色定理证明中可约化构型和放电过程的程序集合。项目使用 C# 实现构型归约、放电法、数据模型转换和 Graphviz 图形导出；仓库中也保留了 Pascal 原型、论文材料以及用于生成 633 个不可约构型拼图的 Python 脚本。

仓库中的主要数据文件 `unavoidable.conf` 包含 633 个不可避免构型，可作为归约、放电验证、格式转换和可视化的输入。

> 四色定理指出：任何平面地图都可以只用四种颜色进行着色，使相邻区域颜色互不相同。

## 功能概览

- **构型归约**：读取并处理构型集合，执行可约化构型的归约操作。
- **放电法验证**：加载放电规则和 presentation 数据，运行放电过程验证。
- **构型模型**：将 `.conf` 数据转换为 JSON，再转换回 `.conf` 格式。
- **结构导出**：将构型导出为 DOT 文件，并通过 Graphviz 渲染为 PNG、SVG 或 PDF。
- **数据可视化**：使用 Python 将 `unavoidable.conf` 中的 633 个构型组合成一张分组拼图。
- **嵌入坐标支持**：程序可解码配置文件中的 RSST 坐标（`1024 * x + y`），用于按原始布局绘图。

## 项目结构

| 文件或目录 | 说明 |
|---|---|
| `Program.cs` | 命令行入口；提供归约、放电、模型转换与导出命令 |
| `Reducer.cs` | 构型归约实现 |
| `Discharger.cs` | 放电法实现 |
| `ConfigurationModel.cs` | 构型数据模型、`.conf` 解析及 JSON 转换 |
| `DotExporter.cs` | 将构型导出为 Graphviz DOT 格式 |
| `unavoidable.conf` | 633 个不可避免构型的数据集合 |
| `rules` | 放电规则数据 |
| `present7`～`present11` | 放电法 presentation 数据 |
| `discharge.pas` | Pascal 实现或原型 |
| `render_mosaic.py` | 生成全部构型拼图的 Python 脚本 |
| `configurations_mosaic.png` | 已生成的构型拼图示例 |
| `*.pdf`、`*.ps` | 四色定理、归约和放电法相关资料 |

## 构型示例

![633 个不可避免构型拼图](configurations_mosaic.png)

项目中的构型文件采用文本块格式：

- 第一行：构型名称或 weight/cost 名称
- 第二行：顶点数 `n`、环大小 `r`、可扩展着色数、最大一致子集
- 第三行：收缩对信息
- 接下来：每个顶点的编号、度数和邻接顶点
- 最后：顶点嵌入坐标

## 环境要求

### C# 程序

- .NET 11 SDK
- 命令行环境（Windows、Linux 或 macOS）

项目目标框架为 `net11.0`，请先确认本机已安装兼容版本的 .NET SDK。

### 图片导出

若要使用 `model image` 渲染图形，需要安装 Graphviz，并确保 `dot`、`neato` 等可执行文件已加入 `PATH`。

### 拼图脚本

Python 拼图脚本需要 Pillow：

```bash
python -m pip install pillow
```

## 编译与运行

克隆仓库：

```bash
git clone https://github.com/yyl-20020115/FourColorReducer.git
cd FourColorReducer
```

编译：

```bash
dotnet build
```

运行：

```bash
dotnet run
```

不指定参数时，程序默认读取 `unavoidable.conf` 并运行归约流程。

## 命令行用法

### 构型归约

读取默认构型文件：

```bash
dotnet run
```

显式指定归约模式：

```bash
dotnet run -- reduce
```

读取指定构型文件：

```bash
dotnet run -- reduce path/to/configurations.conf
```

也可以直接将配置文件作为第一个参数传入：

```bash
dotnet run -- path/to/configurations.conf
```

### 放电法验证

```bash
dotnet run -- discharge <presentation-file> [lineno] [print-mode]
```

例如：

```bash
dotnet run -- discharge present10
```

参数含义：

- `<presentation-file>`：放电 presentation 文件，如 `present7`、`present10`
- `[lineno]`：可选的起始行号或断点位置
- `[print-mode]`：可选的打印模式

具体行为取决于数据文件和放电程序中的实现。

### 构型数据模型

查看构型数量：

```bash
dotnet run -- model info unavoidable.conf
```

查看第 N 个构型：

```bash
dotnet run -- model info unavoidable.conf 1
```

将 `.conf` 转换为 JSON：

```bash
dotnet run -- model json unavoidable.conf unavoidable.json
```

将 JSON 转换回 `.conf`：

```bash
dotnet run -- model conf unavoidable.json unavoidable_roundtrip.conf
```

导出单个构型的 DOT：

```bash
dotnet run -- model dot unavoidable.conf config.dot 1
```

导出全部构型为一个包含多个 cluster 的 DOT 文件：

```bash
dotnet run -- model dot unavoidable.conf all.dot all
```

## 图形可视化

渲染第一个构型为 PNG：

```bash
dotnet run -- model image unavoidable.conf config.png 1 png neato
```

使用构型文件中保存的坐标布局：

```bash
dotnet run -- model image unavoidable.conf config.png 1 png pos
```

导出 SVG：

```bash
dotnet run -- model image unavoidable.conf config.svg 1 svg dot
```

渲染全部构型：

```bash
dotnet run -- model image unavoidable.conf output-images all png neato
```

支持的格式：

- `png`
- `svg`
- `pdf`

支持的布局：

- `neato`
- `dot`
- `fdp`
- `circo`
- `twopi`
- `pos`（使用 `unavoidable.conf` 中保存的坐标，内部调用带位置模式的 Graphviz 布局）

## 生成 633 构型拼图

使用仓库内默认文件：

```bash
python render_mosaic.py
```

指定输入和输出：

```bash
python render_mosaic.py unavoidable.conf configurations_mosaic.png
```

脚本会：

1. 解析 `unavoidable.conf` 中的 633 个构型。
2. 根据构型名称中的 cost 前缀分组。
3. 绘制邻接边、环顶点、内部顶点和收缩对。
4. 输出分组彩色拼图。

## 数据格式说明

RSST 坐标按以下方式编码：

```text
coordinate = 1024 * x + y
x = coordinate / 1024
y = coordinate % 1024
```

因此，坐标数据既可用于原始构型展示，也可在转换为 JSON 后继续进行结构化处理。

## 参考资料

仓库中包含以下 PDF 和 PostScript 文件：

- `4CT-zh_CN.pdf`：四色定理相关中文资料
- `4CT.pdf` / `4CT-Program.pdf`：四色定理及程序资料
- `reduce.pdf` / `reduce.ps`：归约过程资料
- `discharge.pdf` / `discharge.ps`：放电法资料

## 许可证

当前仓库中未提供明确的许可证文件。若计划分发、修改或用于商业用途，请先与项目作者确认授权条款。

## 致谢与说明

本项目面向四色定理的可约化构型、不可避免构型集合及放电法研究。仓库内容同时保留了 C#、Pascal 和 Python 多种实现与辅助脚本，适合用于验证、数据转换、算法复现和可视化分析。
