# tools

生成资源与文档配图的脚本。改界面、改图标或改采样后，对应产物要跟着更新。

全部命令都在**仓库根目录**执行。

```bash
python tools/_gen_keymap.py   # docs/images/keymap.png —— 键位与音阶图
python tools/_gen_flow.py     # docs/images/flow.png   —— 曲谱到输出的链路图
python tools/_gen_icon.py     # app.ico / app.png / docs/images/logo.png
python tools/_gen_samples.py  # Resources/harmonica_samples.bin（需设置 TDHP_HARMONICA_SRC）
python tools/_gen_ui.py       # docs/images/ui.png     —— 界面截图 + 区域标注
```

依赖 `pillow` 与 Windows 自带的微软雅黑（`C:/Windows/Fonts/msyh.ttc`）。

## 更新界面标注图

1. 重新截图并覆盖原图（不要在窗口标题栏可见时用 `--shot`，它会把标题栏叠进客户区）：

   ```bash
   src/DeltaHarmonica/bin/Debug/net10.0-windows/DeltaHarmonica.exe --shot-dwm docs/images/ui_raw.png
   ```

2. 跑 `python tools/_gen_ui.py`；
3. **打开生成图人工核对**六个框是否还框在对应区域上。

标注框坐标不再写死在脚本里：`_gen_ui.py` 调程序的 `--dump-layout`，拿六个面板的真实矩形内缩 8px 画框。
布局改完重跑脚本即可；徽章位置仍按面板内容人工避让，生成后需目视核对。

## 采样库

源 ogg 不放进仓库。设置 `TDHP_HARMONICA_SRC` 指向 39 个 `Harmonica_*.ogg` 的目录后运行 `_gen_samples.py`，
脚本用 ffmpeg 解码、按基频校准音高、重采样、保留自然起音段并剪出无缝循环体，打包成 `harmonica_samples.bin`（THS2）。
源文件的音名标注比实际发声高一个八度（`Harmonica_C4.ogg` 实际发 C3），目标音高 m 取标注 m+12 的文件。
生成参数说明见脚本头注释。
