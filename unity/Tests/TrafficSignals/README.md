# 交差点の信号機と踏切の検証

## 実行

```powershell
./run.ps1
```

Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。Unity の場所は csproj から求め、`-UnityExe` で指定もできる。

結果は `unity/Temp/TrafficSignalsQA` に出る(`result.txt`・配置の一覧を含む `qa.log`・交差点ごとの俯瞰 `*-overview.png` と運転席視点 `*-driver.png`)。

踏切は単線、斜めの複線、歩行者道、LRT専用軌道、右側通行の一方通行で進入口ごとの設備、敷板、通過高さ、LODを確認する。併用軌道、モノレール、未開通、行き止まりも判定する。`level-*-isometric.png` は各踏切の全景、`level-single-{close,normal,far}.png` は同じ視点で各LODを指定して描いた設備。

単線では運行時計を進め、警報灯の交互点灯、遮断桿の到達位置、連続通過・周回をまたぐ遮断、横断者が退出するまでの降下待ちも確認する。一般車・バス・後続車と歩行者を同時に進め、待ち行列の車間、乗降時計、開放後の再発進を検証する。通過中の状態は `level-queue.png` に保存する。環境変数 `GENESIS_CROSSING_FRAMES` を `1` にして実行すると、正面の開閉と車列を毎秒15枚の連番画像（`level-single-intro-*.png`、`frames/*.png`）にも保存する。
