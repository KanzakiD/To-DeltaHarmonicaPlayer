# 曲库生成工具

把谱面转成本程序可读的文本曲谱（`src/DeltaHarmonica/scores/*.txt`）。

曲库目前 534 首，由下面两个脚本批量生成，另有 1 首手工维护的内置示例《嘉豪小曲》。

源地址与本地谱源目录不写进仓库，用环境变量传入：

| 变量 | 用途 |
| --- | --- |
| `TDHP_LIBRARY_BASE` | 在线曲库根地址，`scan.py` 从这里拉清单与谱面 |
| `TDHP_GTI_SONGS` | 带轨道谱面的本地目录，`gti_import.py` 从这里读 |

## 另一套带轨道的谱源

按秒记录、带轨道名、音域多数已经在 48–85 之内。

```bash
python gti_import.py ../scores_gti      # 全量转换 + 与现有曲库比对，输出 report.csv
python gti_apply.py ../scores_gti/report.csv ../../src/DeltaHarmonica/scores   # 按审定清单写入
```

`gti_import.py` 给出的"替换/保留/待核对"只是建议。**入库清单必须人工审定**：
自动配对会把不同曲目判成重复（`Undertale` 与 `Undertale Battle Against A True Hero`），
替换清单写在 `gti_apply.py` 的 `FORCE_REPLACE` / `FORCE_KEEP` / `FORCE_NEW` 里，改动前先读注释。

转换规则（选轨、BPM 反推、量化误差门槛）见 `gti_convert.py` 文件头与 `docs/交接文档.md` 的曲库生成一节。

## 运行顺序

```bash
cd tools/library

python scan.py        # 1) 拉取曲目清单 + 解码全部谱面，输出 work/scan.json（首次约 4 分钟）
python gen_all.py     # 2) 筛选并生成曲谱文本到 src/DeltaHarmonica/scores/
```

`work/` 是缓存目录，已被 `.gitignore` 排除：

| 文件 | 内容 |
| --- | --- |
| `work/catalog.json` | 曲目清单（id / 标题 / 作者 / BPM / 时长 / 音数） |
| `work/scan.json` | 每首的可吹性统计（音域覆盖、移调、时长） |
| `work/scores/*.bin` | 解码后的谱面原始字节，重跑不重复下载 |
| `work/manifest.json` | 本次生成的清单（文件名 / 源音数 / 生成音数 / 移调 / 舍弃） |

删掉 `work/scores` 会重新下载全部谱面。

## 谱面格式

在线谱面是二进制封装：base64url → raw deflate → varint 流，字段顺序为 ppq / transpose / tempo map /
拍号 / 小节 / 音符（Δ tick, Δ dur, pitch）。

解码逻辑见 `scan.py` 的 `decode`。`transpose` 是谱面的移调字段，**不并入** `pitch`；
`gen_all.py` 只在原调超出音域、移调后能进音域时才应用它。

## 转换规则

- 起点量化到 1/4 拍。每个音的绝对时间独立量化，误差不累积；总长误差 ≤ 1/4 拍。
- 同一起点有多个音时取最高音，与程序内 MIDI 导入的多声部策略一致。
- 单音时值 = min(原始时值, 到下一音的距离)，下限 1/4 拍。
- 超过 8 拍的空档压缩到 2 拍，压缩量记在文件头的 `@note` 里。
- 音高超出 C3–C#6 的音直接舍弃，舍弃数记在 `@note`；单首舍弃超过 3% 的整首不收。

**时值写法有个坑**：`-` 的含义是「在 1 拍基础上加 1 拍」，所以整拍音不能再写 `-`，
否则会多出 1 拍。`dur_suffix` 里对此有注释，改动前先看反算校验。

## 筛选条件

| 条件 | 值 |
| --- | --- |
| 可吹性 | 原调可吹（≥98% 音在音域内）或移调后可吹 |
| 音数 | 20 – 1200 |
| 时长 | 15 – 300 秒 |
| 标题 | 排除带「瑕疵 / 吞音 / 未完成 / 测试」等质量标注的 |
| 重复 | 标题 + 音数 + BPM + 时长四者相同视为同一首的不同上传版本 |

## 生成后必须验证

```bash
# 曲库完整性已纳入自检，会逐首解析并检查音高可吹
dotnet run --project tests/CoreTests/CoreTests.csproj -c Release

# 需要逐首明细时
dotnet run --project tests/CoreTests/CoreTests.csproj -c Release -- \
  --verify-dir src/DeltaHarmonica/scores work/verify.csv
```

自检里的 `[7.7] 曲库完整性` 会拦住三类问题：文件解析失败、解析出 0 个音、
音高不在可吹范围。批量入库最容易出的就是这三种，且只会在用户点开时才暴露。
