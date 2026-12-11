# unity

City Genesis の3D描画と入力を担当する Unity プロジェクト。都市データはコアから HTTP で取得する。デスクトップ版では Tauri のUIと、Windows は MMF、macOS(`Assets/Editor/MacBuild.cs` で作る)はローカルのソケットで連携する。同じプロジェクトからブラウザ版の Web ビルド(WebGPU。`Assets/Editor/WebBuild.cs`)も作り、そのときUIとはページの JS で連携する。作業対象のサブディレクトリに AGENTS.md がある場合はそちらも読む。

## Assets/Scripts の領域

| ディレクトリ | 責務 |
| --- | --- |
| `API/`・`IPC/` | コアとの HTTP、UIとの IPC |
| `DataLoaders/` | データ取得・差分更新・LOD・描画物の寿命 |
| `MeshGenerators/` | 建物・道路・区画・地形のメッシュ生成 |
| `InputHandlers/`・`Editors/` | 入力の配送と編集状態の管理 |
| `VisualHandlers/` | 表示モード・ハイライト・可視化 |
| `Vehicles/`・`Weather/` | 交通・環境・音の描画演出 |
| `Animations/` | 建物の動きの描画演出 |
| `Interior/` | 建物内部の閲覧・演出モード |
| `Tutorial/` | UIから指示された一時的な案内と制限 |
| `Utils/`・`UI/` | 共通処理と3D側のUI部品 |

## 共通ルール

- ワールド原点はマップ中心、東は +X、北は +Z。パス・ノードの相対Yと絶対標高、Unity とコアのセル番号を混同せず、既存の変換を使う。原点シフトは行わない。
- 地形高さは `Utils.GetGroundHeight`、パス・ノードの相対Yの基準面(水の上は水面)は `Utils.GetPathSurfaceHeight` を使う。形状・高さ・接続の共有計算を各利用側で再実装しない。
- HTTP は `ApiClient`、UI連携は共通 IPC を通す。`UnityWebRequest` を直接作らない。
- コアへ送るのはプレイヤーの操作だけ。描画の結果(車や人の位置、動きの状態、描画LOD、グラフィック設定)をコアへ送らない。
- 動き・交通・接写モデルなどの演出と詳細な描画は、プレイヤーのグラフィック設定(`GraphicsConfig`)で止められるようにする。止めても選ぶ・建てるなどの操作が変わらずできるようにする(`docs/ja/geometries/Y_演出の原則と建物の動き.md`)。
- 入力モードと表示モードは別の責務。編集時の切り替えは共通のステート・表示管理を通す。
- 実体の識別は `ObjectIdInfo` を使い、GameObject 名を解析しない。クリック対象のコライダー・タグ・入力ハンドラを整合させる。
- 大量の生成・更新は共通フレーム予算と既存の逆引き・空間索引を使う。毎フレームの全件走査を増やさない。
- Unity API はメインスレッドで扱う。生成したメッシュ・材質の所有と解放を明確にし、共有アセットを破棄しない。
- 別スレッドに逃がす重い計算は `Task.Run` ではなく `Utils/BackgroundWork` を通す(Web ビルドにはスレッドが無いため)。
- Windowsデスクトップ版とブラウザ版を対象とする場合の違い(スレッド・Win32・IPC の運び方)は `BackgroundWork`・`WindowUtil`・`IpcTransport` の中だけで切り替える。呼び出し側に `#if UNITY_WEBGL` を書かない。
- モデルの原本は `blender/`、FBX は書き出し物、Resources のミラープレハブと建物・車両のモデルの表(`Resources/Config/model_weights.json`。`Tools/Asset Packs` で作り直す)は生成物。モデルを足す・移動・削除したら対応するミラーと表も整合させる。
- モデルは `ModelManager`、名前で引く材質は `AssetPackStore` を通す(都市のアセットパックを先に使うため。`docs/ja/geometries/X_アセットパック.md`)。都市ごとに違いうる資源やマスターの解決結果を持つキャッシュは `AssetPackStore.CityChanging` で捨てる。
- 冗長ログは `UnityLog.If` の共通フラグを使う。ホットパスで無条件に出力せず、起動引数や認証情報をログへ載せない。

## 参照先

- 起動・通信: `docs/ja/programs/コンポーネント連携.md`・`docs/ja/programs/IPC連携の整理.md`。
- ロード・LOD: `docs/ja/geometries/H_バックエンドデータロード.md`・`docs/ja/geometries/E_LOD処理.md`。
- 検証は `unity/Tests/` の対象ごとの README と実行ハーネスを使う。本編のシーン・マスター・モデルを検証用に変更しない。
