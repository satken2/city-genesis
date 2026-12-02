# パスの遠景モデルの検証

## 実行

```powershell
./run.ps1
```

Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。

`Assets/Models/Paths` の `far.fbx`・`far_elevated.fbx`(送電線・桟橋を除く)を独立プロジェクトへ写し、`PathFarModel` が実際に並べる形で頂点数・幅・長さ・厚み、高架区間の切り替え、床を持たないモノレールの遠景だけの区間(`RoadPath.CreateFarSections`)、1kmあたりの頂点数と生成時間を確かめる。

結果は `unity/Temp/PathFarQA` に出る(`result.txt`・`qa.log`・確認画像)。確認画像は、高架(導水管は高さ3m、ほかは14m)を遠景モデルを持たない板(`*-plate`)と遠景モデル(`*-far`)で実際の橋脚と並べ、遠く・横・斜め上から撮ったもの(高速道路104の `highway-*`、複線421の `rail-*`、相対式の駅471の `station-*`、島式の駅472の `island-*`、モノレール501の `monorail-*`、モノレールの駅502の `monorail-station-*`、ロープウェイ601の `ropeway-*`、ロープウェイ乗り場602の `ropeway-station-*`、高さ3mの支えに載せた導水管1201の `pipe-*`)、幹線道路241の地上→高架→地上(`arterial-distant.png`)、半径200mの曲線(`curve-distant.png`)。材質は名前ごとの単色で塗る。

合格すると、本編に無い遠景モデルのフォルダの meta・FBX の meta・ミラープレハブを本編の `Assets` へ写す(既存の meta と GUID が食い違えば止まる)。
