# 爆破エフェクトの検証

## 実行

```powershell
./run-unity.ps1
```

Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。Unity の起動先は `run-unity.ps1` で指定する。

スクリプトは Unity を起動してすぐ戻るので、Unity の終了を待って `unity/Temp/ExplosionQA` の `result.txt` と `qa.log` を確認する。底面半径の異なる建物で粒子の広がりと消える順序を検証し、`Captures/` に幅12mの模擬瓦礫で乱数と撮影時刻を固定した比較用画像を出力する。
