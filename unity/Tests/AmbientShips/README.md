# 環境演出の船舶と旅客機の検証

実際のFBXと本編の描画処理で、外形・向き・別名・LODの切り替えを検証する。旅客機は車輪の接地と翼端灯の位置、昼夜による客室窓の発光も確認する。

## 実行

```powershell
./run.ps1
```

Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。

結果は `unity/Temp/AmbientShipsQA`(`-QaRoot` で変えられる)に出る(`result.txt`・`qa.log`・船ごとの `<モデル名>_lods.png`・`_close_bow.png`・`_close_aft.png`)。
