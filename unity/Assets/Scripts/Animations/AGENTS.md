# Animations

表示中の建物の動き(クレーンの旋回、風車の回転、煙など)を描く。動きは見た目だけの演出で、コアの結果を読むだけで何も書き戻さない。動かす部品や場所の切り出しは MeshGenerators、建物の生成と寿命は DataLoaders が担当する。

## 共通ルール

- 動きは種類ごとに `BuildingAnimation` を継承した1クラスにし、`BuildingAnimations` の表へ登録する。建物への取り付けはこの表だけが行う。
- どの建物のどこを動かすかは、モデルの中の目印か配置のコードが示す。動きの側で建物のバリアント番号を見て分岐しない。
- 乱数は `BuildingAnimation.Sample` で建物のIDと、時刻かターンの番号から決め、`UnityEngine.Random` を使わない。描画LODの切り替えや作り直しのあとも同じ動きになり、保存が要らない。

## 参照先

`docs/ja/geometries/Y_演出の原則と建物の動き.md`。動かす部品をモデルから切り出す規則は `MeshGenerators/Buildings/BuildingMotionParts.cs`。
