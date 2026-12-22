# 路面標示の描画検証

## 実行

```powershell
./run-unity.ps1 -Wait
```

`-Wait` を省くと、Unity を起動してすぐ戻る。

Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。Unity の実行ファイルは `-UnityExe` で指定できる。

結果は `unity/Temp/RoadMarkingsQA` に出る(`result.txt`・`qa.log`・描画画像の PNG)。

歩道のない舗装道路は、平地を想定した幅6mの断面で路面の高さと路肩の埋まり方を検証する。`pavement.png` と `pavement-unworn.png` は同じ位置から撮ったタイヤ跡の有無の比較用で、路肩の接写は `pavement-edge.png`、曲線での摩耗の連続性は `pavement-bend.png` で確認できる。

耐久度の変化は同じ道路を同じ視点から撮った `wear-100.png`、`wear-70.png`、`wear-30.png`、`wear-0.png` で比較する。都市キャッシュの耐久度を戻した `wear-repaired.png` は新設時と画素単位で一致することを確かめる。

行き止まりは `end-walk.png` が歩道の折り返し、`end-212.png` が歩道なしの舗装、`end-201.png` が未舗装、`end-241.png` が中央分離帯のある街路、`end-100.png` が高速道路、`end-deck.png` が高架。別の道路を接続したときの部品の消去とクリック判定、短い坂道や描画区間の切り口、トンネルの閉塞壁はメッシュで検証する。
