# 脚本整写源文件把行尾改成 CRLF：git 判全文重写，文档行号锚点集体作废

- 影响范围：任何「用 node/sed 读全文再写回」修改 src/**/*.cs 的操作（本项目 atlas 文档大量依赖 `文件:行号` 锚点，一次误伤 = 几十处锚点作废）
- 复现条件：仓库 `core.autocrlf=true` 且索引内 blob 是 LF（easyTodo 当前即此状态），脚本却按 `\r\n` join 回去

## 表象

一次很小的改动（`src/easyTodo.App/MainWindow.xaml.cs` 里两行 if 修正）之后：

```
git diff --stat → 8342 行改动（文件才 4203 行）
git ls-files --eol → i/lf w/-text ← 工作区被判成 binary text
git diff --numstat --ignore-cr-at-eol → 111 47 ← 真实改动只有这些
```

后果不只是 diff 难看：atlas 文档里的 `src/easyTodo.App/MainWindow.xaml.cs` 一类锚点全部对不上，review 时也看不出到底改了哪几行。

## 根因

`core.autocrlf=true` 下，git 在检出时把索引里的 LF 转成工作区 CRLF、提交时再转回 LF。这套归一化**只对 git 认定的文本生效**。脚本整写时把行尾统一成 CRLF 且文件里出现孤立 CR（本次是两处行尾残留单个 `\r`），git 的文本探测失败报 `w/-text`，归一化被跳过 —— 于是索引侧看到的就是「每一行都变了」。

再叠一层：项目里已有文件本身行尾就不一致（`docs/atlas/features/纸堆主界面.md` 实测带 CRLF 的表格行与 LF 的段落混排），脚本一刀切 `join("\r\n")` 时，改的是没被编辑的那些行的字节，真实改动被淹没。

## 已采用的修复

1. 定位真改动：`git diff --numstat` 与 `git diff --numstat --ignore-cr-at-eol` 对比，后者给出的才是本次实际行数（111/47）。
2. 把被污染的源文件转回 LF（`s.replace(/\r/g,"")`），删掉残留的孤立 CR；复核 `git diff --numstat` 与 `--ignore-cr-at-eol` 两个数字一致、CR 字节数为 0。
3. 后续同类修补一律改用定点编辑（Read 出上下文 → 字符串锚点替换），不做全文件 join。

## 复发防护

- **规则**：本项目改 `.cs`/`.md` 优先用定点编辑工具；必须脚本改写时按 utf8 读、**保持原行尾**（不确定就写 LF，索引即 LF），并在同一次操作里做三步校验：
 ```bash
 git diff --numstat -- <file>
 git diff --numstat --ignore-cr-at-eol -- <file>
 git ls-files --eol -- <file> # 期望 i/lf w/crlf 或 i/lf w/lf，出现 w/-text 立刻回滚
 ```
 两个 numstat 不一致 = 只剩行尾噪音，真实改动被掩盖。
- 写完立刻看 `git status --porcelain` 里有没有意外文件；本仓库没有 `.gitattributes`，行尾完全依赖 `core.autocrlf`，脚本无法指望仓库兜底。
- 备份文件（`.lfbak` 一类）用完即删，别让它进 `git status`。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 受害文件：`src/easyTodo.App/MainWindow.xaml.cs`（本次净改动 111 增 / 47 删）
- 依赖行号的文档：`docs/atlas/glossary.md`、`docs/atlas/features/*.md`（行尾误伤会让整批锚点漂移，见 [atlas/README.md](../../../README.md) 的 check-drift 约定）
