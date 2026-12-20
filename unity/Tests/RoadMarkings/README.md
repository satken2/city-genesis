# 路面標示の描画検証

## 実行

```powershell
./run-unity.ps1 -Wait
```

`-Wait` を省くと、Unity を起動してすぐ戻る。

Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。Unity の実行ファイルは `-UnityExe` で指定できる。

結果は `unity/Temp/RoadMarkingsQA` に出る(`result.txt`・`qa.log`・描画画像の PNG)。

歩道のない舗装道路は、平地を想定した幅6mの断面で路面の高さと路肩の埋まり方を検証する。`pavement.png` と `pavement-unworn.png` は同じ位置から撮ったタイヤ跡の有無の比較用で、路肩の接写は `pavement-edge.png`、曲線での摩耗の連続性は `pavement-bend.png` で確認できる。
