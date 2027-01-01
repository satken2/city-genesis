---
name: genesis-path-parts
description: City Genesisの道路・線路パーツ3Dモデル(body/line/sidewalk/wall/tree/pillar/track/platform等のFBX)をヘッドレスBlenderで制作・検証するときに使う。「道路モデルを作って」「線路パーツを作りたい」「歩道やガードレールを追加」など、Assets/Models/Paths配下のFBXを新規作成・修正する作業では必ずこのSkillに従うこと。Unity側のメッシュ生成コードの話は genesis-path-geometry を使うこと。建物パーツの制作は genesis-building-parts を使うこと。
---

> **パス表記の基準**: 公開側のパスは `city-genesis` リポジトリのルート起点。`genesis-core/`・`genesis-gallery/` は別の非公開リポジトリのルートを示し、並置を前提としない。利用できる場合だけ実際の配置に読み替え、手元に無い場合は公開側で確認できる範囲を扱う。

# 道路・線路パーツの制作・検証

制作基盤(ヘッドレスBlender・ライブラリ.blend・バリデータ・ギャラリー)は
建物パーツと共通なので、**まず [[genesis-building-parts]] の「実行環境」と「鉄則」を読むこと**
(Blenderの起動方法はOSと配布形式に応じて確認する。WindowsでStore版を使う場合は実行エイリアスとログ取得にも注意する)。
本Skillはパス(道路・線路)固有の差分を記述する。非公開制作ツールを使う手順は、そのツールが利用できる場合にだけ適用する。`pipeline/`・`validator/`・`out/` と制作コマンドの実行場所は `genesis-gallery` のルートで、公開側ファイルを渡す引数は絶対パスに読み替える。

## 鉄則(パス固有)

1. **規約の正本**は、パーツを置く Unity のコードのコメントとバリデータ。制作前に必ず読む:
   - 全体像: `docs/ja/geometries/G_道路メッシュの生成.md`(線路・駅は `N_線路メッシュの生成.md`)
   - 原点・向き・寸法の前提: `unity/Assets/Scripts/MeshGenerators/Paths/` の `RoadPartHeights.cs`・`RoadPath.cs`・`TrackPath.cs`・`PathTunnelParts.cs` などのコメント
2. **最小構成から始める**(下記)。パーツ種類は多いが全部作る前提ではない。
3. **マテリアルは既存を流用する。** 道路系の接頭辞は `PATH_*`
   (`pipeline/materials.py --category Paths` で一覧・検索)。
   パスの色で塗る部分(吊り橋の主塔・トラスなど)は `PATH_PAINT` にする。地の色と質感は `PATH_METAL` と同じで、
   Unityがパスの色(マスターの `default_color` を持つバリアントだけ)で塗り替える。
4. **寸法はマスターデータに従う。** `master.yaml` の `path_master[variant]` の
   `width` / `sidewalk_width` / `side_width` / `wall_width` / `center_width` /
   `tree_spacing` / `pillar_spacing` / `wire_spacing` / `platform_width` が
   配置の基準になる。**`width` は道路全体の幅で、歩道はその内側に含まれる**
   (歩道幅を足すのではない)。
5. モデルの編集は `blender/paths.blend`。書き戻しは
   `pipeline/library.py export --category paths --only p1/sidewalk`。

---

## 通常・接写モデルの作り分け（制作時に必ず確認）

**道路・線路の制作では、通常と接写で何を分けるかを必ず決める。** 既存モデルと組み立て外観を確認し、通常の形状・面数を基準にする。LOD追加だけを理由に道路の規格、軌間、ホーム形状、構造形式や設備配置を変更しない。規約の正本は上の鉄則1のコード(パーツを置くコード)のコメント。

| 詳細度 | 命名と制作方針 |
|---|---|
| Normal（無印、必須） | `p{variant}/{part}.fbx`。走行面、縁、軌道、構造の輪郭を保ち、細かな金物・溝・面取りを抑える。大量反復されるので単品の面数だけで判断しない |
| Close（必要な部品のみ） | 同じフォルダの `{part}_close.fbx`。留め具、レール締結部、手すりの細い桟、厚みや面取りなど、近距離で見える構造上妥当な細部を加える |
| Far（任意） | 同じフォルダの `far.fbx` 1体。路面・柱・鉄塔・電線などをまとめ、パーツに分けない。進行方向の長さが1タイルで、Unityが点列に沿って並べて長さ方向だけ伸ばす（幅・高さは実寸）。原点はパスの描画基準（路面。送電線は地表）。高架区間だけ姿の変わるバリアントは `far_elevated.fbx` を持ち、Unityが高架区間で切り替える。どちらも外観→バリアントの順に探し、タイプのフォルダは探さない。無ければマスターの `width` の板 |

### `_close` が実際に使われる対象

- ホームドアは独立パーツ `platform_door`(+`_close`)で、淵と同じ原点・8m周期で線路ごとに置かれる(プレイヤーが設備として選ぶ)。閉状態の外観モデル。

- ロープウェイ602の`station_shell`も`CreateSplineMesh`を通り、`station_shell_close`へ切り替わる。ホーム461・462・502と602の接写設備は、非公開の制作ツール`genesis-gallery/pipeline/jobs/build_platform_close.py`が通常モデルから著作する。通常の各ジョブを再実行したら接写ジョブも後に実行する。8m周期・原点・bbox・材質を保持する。再生成・実Unity検証・ミラー同期は同ツールの`pipeline/jobs/platform_close.md`を参照。
  602は標準が建物型、外観1が開放型。裏の端の入口棟(`station_hall`・`station_hall_base`・`station_entrance`)の原点・向き・伸縮は `RopewayStation.cs` のコメントに従い、接写は持たない。

- スプラインに沿って敷く `body / line / sidewalk / wall / wall_underground / ceiling_underground / center`、線路の `track / wire / platform / platform_wall` が対象。高架用も `body_elevated_close` / `track_elevated_close` の命名で扱う。鉄道の架線柱・門型梁(`pole / beam`)も `TrackPath.GeneratePolesAndBeams` が `PathDrawContext.ResolvePrefab` 経由で Close へ切り替える。
- 送電線1101/1102の`pillar_cap`も専用生成器がCloseへ切り替える。それ以外の`pillar / pillar_cap`などのInstantiate配置、ノード内のコネクタ・終端部品は無印を使う。対象外パーツの接写対応を求められた場合は `genesis-path-geometry` で読み込み経路を確認する。
- 開通した道路の街路樹など、`RoadEquipmentGenerator` がインスタンシングする設備は、無印を解決したパスから `PropRenderModel` が `_close` と `_far` を読み、`InstancedPartRenderer` が投影サイズで切り替える。単色プレビューは板を抜けないので専用遠景を優先する。p221・222・231・303・304・305の街路樹は3段階とも順に自由配置461〜466へ同期する。制作手順は非公開の `pipeline/jobs/foliage.md`。
- 対象パーツのClose解決順は、バリアントの `_close` → バリアントの無印 → タイプの `_close` → タイプの無印。共通タイプにCloseを追加しても、専用バリアントの無印が優先される場合がある。

### 道路・線路の遠景

Farの距離と超遠景で街の全パスに並ぶので、`far` / `far_elevated` は断面を横に並ぶ少数の帯で表し、帯の上面と縦の面(30mの四角形)だけで厚みと材質を表す。
帯は路面の部品(`far` は `body`、`far_elevated` は `body_elevated`)を Unity と同じ位置・幅に置いた床(断面で離れた管・索は部材ごと)、床を持たないモノレールは軌道ごとの桁、軌道数2以上の駅は Unity がホームを置く2か所のホーム(単線の駅はホームの側がパスごとに変わるので床だけ)、索道の駅の建屋。
帯の上面は部品の最も高い上向きの面で最も広い材質、縦の面は帯の下端(床は壁の天端から)まで下ろし、最も低い部品の横向きの面で最も広い材質にする。接するか重なる同じ姿の帯は1本にまとめる。
長いパスの遠い区間の遠景は床の区間LODが並べ、床を持たないパスには Unity が中心線に遠景だけの区間を置く。
地上と高架で姿の変わらないバリアントは `far` を、高架区間だけ桁と高欄を描くバリアントは `far_elevated` を作る(地上区間の `far` は、板と見た目が変わるものだけ作る)。
著作・対象・再生成は非公開制作ツールgenesis-galleryの `pipeline/jobs/path_far.md` と `build_path_far.py`、実FBXの検証は `unity/Tests/PathFar/run.ps1`。

### 造形・軽量化・検証

- **無印と原点・bbox・マテリアル構成を一致させる。** 路面高、横幅、タイル長、端の接続断面を変えずに差し替えられる形にする。建物の「前方へ1.5m追加可」の例外はパスに適用しない。
- 舗装目地・路面模様・広告文字は画像や法線マップを優先し、石や文字を1個ずつメッシュ化しない。画像で十分な部品は通常と接写で同じ簡素な形状を使い、同形の `_close` を量産しない。画像の追加は `asset-credits` に従う。
- **連続部材と点設備を混同しない。** 短く圧縮・反復される壁や歩道に、一定間隔で置くべき設備を焼き込まない。軌道・ホームなど著作周期を保つパーツは、下記のタイル長・曲線用分割規約を維持する。左右ミラーで文字が反転しないかも確認する。
- Normalで過剰な金物や細分割は省き、Closeへ寄せる。ただし走行面、レール頭部、ホーム縁、支持構造の連続性を壊す間引きはしない。通常の意匠を保ったまま、実際の反復数を含めて軽量化する。
- ギャラリーを更新し、変更前／通常／接写を同じ長さ・視点で比較する。単品に加えて、直線・曲線・左右配置・接続端を確認し、対象なら高架や駅でも確認する。通常・接写の三角形数とUnity推定頂点数を記録し、バリデータと対象のUnity検証を実行する。パーツの見た目だけでなく、実際のClose解決経路で切り替わることまで確認する。

## 最小構成の原則

**必須は `body` ただ1つ**(線路は `body`=道床 と `track`=軌道)。
これが無いとスプラインに沿った白い板にフォールバックする。
他はオプションで、無ければそのパーツをスキップする。地下の壁・天井だけは専用モデルが無くても既定のコンクリート形状を生成する。トンネルの坑門はパーツを持たず、Unity が地形から生成する。

| ユーザーの要求に含まれる特徴 | 足すパーツ | 必要なマスター値 |
|---|---|---|
| (必須) 路面・道床 | `body` | `width` |
| 区画線・センターライン | `line` | `side_width` |
| 歩道 | `sidewalk` | `sidewalk_width` |
| 中央分離帯 | `center` | `center_width`(無ければ `line` で代用される) |
| 防音壁・ガードレール | `wall` | `wall_width` |
| 地下トンネルの壁・天井の専用形状 | `wall_underground` / `ceiling_underground` | 壁幅は `wall_width`、高さはパスのクリアランス |
| 街路樹 | `tree` | `tree_spacing` |
| 歩道の縁・中央分離帯の植え込みの帯 | `hedge` / `center_hedge` | `planter_type_allowed`(中央分離帯は `center_width` も) |
| 高架にできる道路の柱 | `pillar` (+ `pillar_cap`) | `height_editable=true`, `pillar_spacing` |
| 他パスをまたぐ門型橋脚・ㄱ型支柱 | `pillar_leg`（柱1本） / `pillar_crossbeam`（門型の横梁）または `pillar_arm`（ㄱ型の腕） | 通常橋脚の干渉時に組み立てる。原点・伸縮方向・幅と腕の上限は `PortalPillar.cs` を参照。鉄道は `p4`、モノレールは `p5` に各タイプ共通の無印、ロープウェイは `p601` に柱と腕を置く |
| **線路**: 軌道(レール+枕木) | `track` | `lanes` |
| 分岐器のレールコネクタ | `rail` (無ければ `track` で代用) | — |
| 電化(架線柱・門型梁) | `pole` / `beam` | `wire_spacing` |
| 駅のホーム | `platform` / `platform_wall` / `platform_panel` | `platform_width` |
| ホームの設備(パスごとの選択で置く) | `platform_door` / `shelter{n}_roof`・`shelter{n}_post` / `platform_bench`・`platform_bin`・`platform_advert` | パスの `platform_door_type`・`shelter_type`(n)・`bench_type`・`bin_type`・`advert_type` |
| LRT停留所のホーム | `lrt_platform`(+ `lrt_platform_end` / `lrt_shelter`) | transit_master のLRT停留所リスト(下記「LRTの併用軌道と専用軌道」) |

### 既存アセットの実例

```
p201/p2002/p2005   1個  body                      (最小構成)
p1   4個  body line sidewalk tree                 (街路=PATH_STREET のタイプ既定)
p2   7個  body line sidewalk tree wall center pillar   (高速道路=PATH_MOTORWAY のタイプ既定)
p4   7個  body track platform pole beam pillar wall    (電化+駅) + 鉄道の駅が共用するホームの設備(shelter1/shelter2 の roof・post、platform_door、各接写、platform_bench・platform_bin・platform_advert)
p411 5個  body track wire pole beam                (電化地上線路)
p413 9個  body track wire pole beam + 接写 + 外観2の 2/wall (電化鉄橋。poleは床組の端縦桁へ張り出し取付。小トラスは外観の大トラスと重なるので持たない)
p461 8個  body track platform platform_wall platform_panel wire pole beam (電化駅。上屋と小物は p4 の設備)
p463〜465 18〜19個 461と同じ線路・架線・高架の14個(メッシュ共有) + platform platform_wall platform_panel + 接写(463=platform_wall_close、464・465=platform_close platform_wall_close) (貨物PF)
p421 13個 411の軌道・架線・高欄(共有) + 幅10mの body・body_elevated・pillar/pillar_cap・11m beam (軌道数2の複線)
p423 11個 413の軌道・架線・架線柱(共有) + 幅10mの床組 body・pillar/pillar_cap・11m beam・外観2の 2/wall (軌道数2の鉄橋)
p471 18個 461のホーム・軌道・架線(共有) + 421の道床・高架桁 + 駅用門型橋脚・17m beam (軌道数2の相対式の駅)
p472 17個 461の軌道・架線(共有) + 幅16mの道床・高架桁・橋脚 + 島式の platform/platform_close (軌道数2・center_width 6 の島式の駅)
```

電化バリアント(411系/461系)のパーツは `pipeline/jobs/build_electric_rail.py`、
軌道数2の鉄道(421/423/471/472。462の桁・橋脚・梁も)は `pipeline/jobs/build_double_track.py` の
コード著作。寸法調整はジョブを直して再実行する(手編集すると再実行で消える)。
411/413/461を作り直したら `build_double_track` → `build_p462` → `build_platform_close` の順に再実行して共有をつなぎ直す。

まず最小構成で作ってギャラリーの組み立てプレビューを見せ、ユーザーの追加指示
(「歩道をつけて」「防音壁を」)を受けてから足す。

---

## ピボット規約(最重要・ここを間違えると必ず破綻する)

配置側はパーツの**原点**を高さオフセットに置き、横位置だけ bounds 中心で補正する。
つまり**高さは原点、横は bounds** が基準になる。

| パーツ | 高さ方向のピボット | 横方向・向き |
|---|---|---|
| `body` | **路面の上面**(上面を高さ0に著作し、厚みは下方向へ伸ばす。Unityは高さを補正しない) | 中心線に配置。**最上面(最高点から2mm以内の頂点)のX幅**が `width` にスケールされる(全体boundsではない) |
| `line` / `sidewalk` / `wall` | **下端**(上方向へ伸ばす) | 左右2つずつ配置 |
| `center` | 下端 | 中心線に配置 |
| `tree` | **接地点**(原点=地面) | Instantiate配置。スケールなし。葉は [[genesis-prop-parts]] の「樹木・植え込みの葉」に従う。葉の板を持つ木は板の無い `tree_far` を必ず持つ |
| `hedge` / `center_hedge` | **下端**(歩道・中央分離帯の上面に置く) | 柵と同じ長さ2mの単位(Blender Y±1)。幅と高さは実寸で、長さだけ伸縮される。両端は同じ断面で閉じる |
| `pillar` | **天端=原点**(柱は下方向へ長めに伸ばす) | 中心線。地下パスには配置されない |
| `pillar_cap` | 路面原点(下方向へ厚みを持つ) | 中心線。Zスケールされない |
| `track` / `rail` | **枕木の下面** | 軌道スロットに実寸配置(スケールなし) |
| `pole` | 設置面(柱は上方向) | 「右側用」。腕金は -X(軌道中心)向き。左側はY軸180°回転 |
| `beam` | スプライン中心の設置面 | X幅が柱間に引き伸ばされる |
| `platform` / `platform_wall` / `platform_door` | **原点=線路中心線・線路面** | 「右側用」。縁は X=+1.5m 固定、上面造形は原点から1.5m高さ。`platform` は淵と支持構造だけ、`platform_wall` は柵・外壁だけを持ち、上屋や小物を焼き込まない |
| `shelter{n}_roof` | **原点=ホームの面の中心線・線路面** | 面の幅4m用に X=±2m で著作し、X だけ面の幅へ伸縮される。伸びても不自然でない部材(屋根板・母屋・鼻隠し・樋)だけで作る。相対式の左右を合わせて線路ごと覆う屋根(502の外観1)だけは、線路側をパスの中心線まで伸ばす |
| `shelter{n}_post` | 同上 | 実寸。柱は面の中心線、+X が外縁側(左の面はXミラー)。柱頭は屋根の X=0 の下面に合わせる |
| `platform_bench` / `platform_bin` / `platform_advert` | 接地点の水平中心 | 点で置く実寸の小物(インスタンシング)。ベンチは -X が正面 |
| `lrt_platform` | **原点=軌道中心線・レール踏面**(上面は踏面+0.30m) | 「右側用」。乗降縁は X=+1.35m 固定。左側はXミラー |
| `lrt_platform_end` | デッキ端の断面中央・レール踏面 | +Z がデッキから外向き。左右対称でミラーしない |
| `lrt_shelter` | デッキ上面・足跡中心 | 開放面が -X(軌道側)。左側はY軸180°回転 |

- **Z方向(進行方向)が1タイル**の長さ。道路の連続面は10m程度でよい(生成側が1m以下へ圧縮して反復する)。
  ホームの淵・外縁・上屋は8mの造形周期を保ち、曲線用の分割をモデル内に持つ。
- **歩道は左側用（Unityの道路中心側が+X）**で右側をXミラーにする。
  **壁・ホームは右側用（道路中心側が-X）**で左側をXミラーにする。
  **架線柱poleは右側用**で左側をY軸180°回転する。
  **標準FBX経由では Blender(x,y,z)→Unity(-x,z,-y)** になる。
  ホームの右側用はBlenderで **-X側**、UnityのsharedMeshで+X側に置く。
  Blenderの再インポートだけではUnityの符号を検証できないため、実Unityでも確認する。
- **ホームの8mタイルを道路の1m上限で圧縮しない。** `TrackPath` は
  platform / platform_wall と上屋(`PlatformFurnishing`)を `maxTileLength: 0` で配置し、曲線追従のため
  モデル内を長手方向1m以下で分割する。上屋柱4m・柵柱1.6mの著作周期を保つ。
- **上屋と小物はホームの面(床の1面)ごとに置かれる。** 線路ごとの `platform` / `platform_wall` に焼き込むと、
  向かい合うホームが1面の島に結合されたとき二重になる。面の幅は駅ごとに違う(片面4m・島式8mなど)。
- **`pillar` は Unity が「天端から地面までの高さ」を丸ごとZスケール倍率として掛ける。**
  天端を原点より下に著作すると、そのオフセットにも倍率が掛かって沈み、
  **どんな高さの高架でも橋脚が地中に埋もれて一切見えなくなる**(バリデータの
  `pillar-top-offset` で検出)。下端は倍率で伸びすぎても地中に隠れるだけなので、
  柱は一様断面で長めに(2〜8m)著作してよい。橋脚梁・ハンチ・門型ラーメンの横梁など
  **スケールさせたくない造形は `pillar_cap` へ分ける**(キャップは実寸のまま置かれ、
  その深さぶん柱が下げられるので天端と自動的に噛み合う)。
- **高架駅(`pillar` と `platform` を両方持つバリアント)では支柱を落とす地面が無い。**
  地上駅のホームを流用すると支柱・リブが空中で途切れる。桁から張り出した床版
  (線路面と同じ高さの連続スラブ)と受け梁を `platform` プレハブに持たせ、
  ホームの支柱はその上に立てる。橋脚は中心線に左右対称に置かれるため、
  片側ホームに合わせて横梁をホーム外縁まで伸ばすと反対側で梁が宙に突き出す。
- **同一バリアント内で高さの基準を必ず統一する。** 路面・道床の `body` / `body_close` は上面を高さ0にし、
  `line`・`sidewalk` は同じ路面原点から著作する。微小な重なりを持たせてもよいが、路面全体の高さをパーツに重ねて含めない。
  Unityは原本の頂点の高さをそのまま使う。導水管・鉄塔・駅舎などの地表原点の構造は、構造自体の高さをモデルに持たせる。

---

## 制作の標準手順

1. `master.yaml` の `path_master[variant]` で寸法・電化・柱間隔・ホーム幅を確認する
2. **最小構成のパーツ種類を決める**。既存の似たバリアント(`p1`/`p2`/`p4`)の構成を
    公開側の `unity/Assets/Models/Paths/p1/` で見て参考にする
3. 既存バリアントに足す場合は、そのバリアントの既存パーツの寸法・高さ基準を
   `pipeline/materials.py --category Paths` と inspect JSON
    (`genesis-gallery/out/inspect/Paths/<variant>/<part>.json`。非公開制作ツールが
    手元に無ければ既存FBXの実測で代用する)で確認する
4. `blender/paths.blend` を開いてコレクション(例 `p2/wall`)を追加・編集
   (`p{数字}` はバリアントIDだが、`p1`/`p2`/`p3`/`p4`/`p12` のような小さい番号は
   `path_type` のタイプ既定パーツ。`p1`=街路・`p2`=高速道路)
5. `pipeline/library.py export --category paths --only p2/wall` でFBX化
6. `validator/validate.py <FBX>` (パスはマテリアル命名検査が対象)
7. `pipeline/build_gallery.py` → ギャラリーの組み立てプレビュー(直線30m敷設)で目視確認
   - `pillar` を持つバリアントは高架状態でプレビューされる
   - `platform` を持つ駅バリアント(`platform_width`設定)はホーム
     (淵+動的デッキ+外縁)付きでプレビューされる。単線の駅は片側、軌道数2の駅は両外側(相対式)、
     `center_width` を持つ駅は軌道の間の1面(島式。外縁なし)(デッキがモデルと食い違えば
     著作寸法が規約とずれているサイン)
   - 電化バリアント(`wire_spacing`設定)は架線・架線柱・門型梁付きでプレビュー
     される(柱間隔は見やすさのため最大15mに詰められる)
   - 線路の軌道・架線は `lanes` 本を TrackPath と同じ横位置(全幅から中央の間隔 `center_width` を除いた幅を lanes 等分した各中心)に並べる
   - `lrt_platform` を持つLRTバリアントは、直線56mの中央に2両編成相当の相対式ホーム
     (両側・両端スロープ・中央の上屋)を置き、`pillar` があっても地上で見せる
   - 交差点・曲線・分岐器・近接線路の結合描画はプレビュー対象外(実機でしか確認できない)
8. **マスターデータの更新が必要か判定し、必要なら反映する**(下記)

---

## モデルを作った後: マスターデータの更新

**パスは特に、パーツを作っただけでは一切描画されないものが多い。**
対応する寸法・間隔がマスターに入っていないと、そのパーツはスキップされる。
モデル作業の最後に必ず下表を確認し、更新が必要なら
[[master-data]] Skill に従ってGoogleスプレッドシートを更新すること。
`master.yaml` は編集禁止の自動生成物なので**yamlを直接書き換えてはいけない**。
シート更新 → 対応する取り込み手順で再生成 → `git diff` 検証、の順で進める。
書き込み権限が無ければ、変更するセルと値を表にしてユーザーに依頼する。

| 作ったパーツ | 入れる必要があるマスター項目(タブ: path_master) |
|---|---|
| `body` | `width`(道路全体の幅。歩道はこの内側に含まれる) |
| `sidewalk` | `sidewalk_width`(0だと歩道の幅が無く実質描かれない) |
| `line` | `side_width` |
| `wall` | **`wall_width`。null だと防音壁は一切描画されない** |
| `center` | **`center_width`。null だと中央分離帯は描画されない** |
| `tree` | `street_tree_type_allowed` / `default_street_tree_type`。個別Pathの `street_tree_type` で有無を選ぶ。`tree_spacing` がnull/0なら20m |
| `hedge` / `center_hedge` | `planter_type_allowed` / `default_planter_type`。個別Pathの `planter_type` で有無を選ぶ。点設備の `planter` と同じ項目で、帯のモデルを持つ道路では帯になる |
| `streetlight` / `fence` / `utility_pole` / `utility_box` | `streetlight_type_allowed` / `fence_type_allowed` / `utility_mode_allowed` と各 `default_*`。描画は個別Pathの設備設定に従う(`RoadEquipmentGenerator.cs`) |
| `pillar` / `pillar_cap` | `height_editable=true` と `pillar_spacing`(高架にできないバリアントでは柱は出ない) |
| `pole` / `beam` | **`wire_spacing`。null は非電化を意味し架線・柱・梁を一切描画しない** |
| `platform` / `platform_wall` / `platform_panel` | **`platform_width`。null はホームなし** |
| `track` | `lanes`(軌道の本数)・`track_type`。軌道の間を広げる島式ホームの駅は `center_width` |
| 新しいバリアントを作った | `type`(フォールバック先のタイプ)・`model_type`・`body_material`・`curve_allowed`・`max_span` 等の行一式 |

パーツの造形寸法とマスター値は**一致させる**こと(特にホームは
`width` / `platform_width` とずれるとデッキと食い違う)。

## 知らないと事故る仕様

- **探す順は 外観 → バリアント → タイプ の3段**(`p{path_variant}/{外観の番号}` → `p{path_variant}` → `p{path_type}`)。
  `path_master.type` が同じバリアント同士でパーツを共有できる。外観はプレイヤーがパスごとに選ぶ見た目で、
  外観のフォルダには標準と違うパーツだけを置く(`_close` はそのパーツと同じフォルダから探す)。
  外観のフォルダを足したら `Tools/Asset Packs` で `model_weights.json` を作り直し(外観の番号の一覧を兼ねる)、
  選択肢に出す名前を `tauri/src/data/pathAppearances.json` と全言語の `path.appearanceNames` に足す(無いと「外観 番号」と出る)。
- `center` が無い場合は `line` が代用される。道路設備(tree/streetlight/fence/utility_pole/utility_box)はモデルが無くても簡易形状で描画し、それ以外の付属パーツは無ければスキップ。
- 道路本体(body)が無いと白い板。線路は **body と track が両方無い場合のみ**白い板
  (道床だけ・軌道だけでも描画は成立する)。
- `platform_panel` は**マテリアル参照専用**でメッシュは描画されない(ホーム上面は
  コードが動的生成する)。建物の `generic-wall` と同じ扱い。
- 地下の側壁・天井は `wall_underground` / `ceiling_underground` を使い、未定義ならコンクリートの既定形状になる。天井は下向きの片面として著作する。ホーム上屋の分離規約は `PathTunnelParts.cs` のコメントに従う。`pillar` は `height_editable=true` のバリアントのみ、かつ地下(負のY)には配置されない。
- 道路設備は切断済み区間の端から3mを空け、設備ごとの開始位相と間隔で配置する(`RoadEquipmentGenerator.cs`)。
  点設備の接地原点はZ=0、街灯は右側配置を基準に-Xへ向ける。柵モデルに支柱を含めない。
  電柱の電線取付位置は接地面+7.6m。柱・鉄道架線柱の配置規則とは区別する。

## LRTの併用軌道と専用軌道

LRTの線路は1本のパスで複線(上下線)を表す。222（幅24m・4車線）／242（幅32m・6車線）は中央寄りの左右1車線を自動車と共用し、軌道中心は最内車線中心（±2.5625m／±2.541667m）。303（幅12m）は中心±1.75mの2軌道、431（幅7m・lanes 2）はTrackPathが±1.75mへ2軌道を敷く（軌道中心間隔3.5m）。道路の`lanes`を道路上の軌道数として扱わない。寸法と配置の正は `LrtRoadParts.cs`・`LrtPlatformParts.cs` のコメント。

- 道路用は`lrt_track`／`lrt_wire`／`lrt_pole`。RoadPathがLrtRoadPartsで追加配置する。通常鉄道のtrack/pole/beamと混ぜない。
- lrt_trackは幅3m、レール中心±0.7175m、踏面Z=0.025m。lrt_wireの中心はZ=5.30m。原点はどちらも路面で、UnityはBODY_ABOVE_SPLINEを加える。
- lrt_poleは道路中心・路面原点の実寸配置。222/242は中央T字柱、303は両側X=±5.4mの2本柱で、各腕が近い方の軌道（±1.75m）へ出る。bounds中心へ再配置しない。架線系はwire_spacingが正の場合だけ描く。
- 303のbodyは幅12mの段差のない舗装。石畳|x|<3.25m（軌道敷）・白い境界帯3.25〜3.45m（PATH_CONCRETE）・暖色レンガ3.45〜5.8m・縁5.8〜6.0m。設備列は±5.1m。
- 431のbodyは幅7.0mの複線道床で、上面Z=0が全幅±3.5mに届く矩形断面（下端-0.55m）。**TrackPathは地上の道床を全体boundsではなく最上面（最高点から2mm以内の頂点）の幅でマスター幅へ伸縮し、原点をスプライン+0.1mに置く**（`RoadPath.GetBodySurfaceBounds`）。法面や軌道間の盛りで最上面が狭くなると道床が数倍に広がって沈むので、最上面を全幅に届かせて横倍率1にする。411/461の台形道床は天端3.7mが5.0mへ伸びて描かれる。砕石の粒は材質の法線マップが表し、道床は接写を持たない。それ以外（wire/pole/beam/高架系）は411とメッシュ共有する。
- 新規バリアントはpath_masterだけでなく、transit_masterのLRT走行・停留所リストにも追加する。

### LRT停留所のホーム

Unityが停留所の下地パスへ相対式ホーム（各軌道の外側）を自動で描く。部品は各バリアントのフォルダに置き（p242はp222と同形状を共有）、無ければスキップする（`lrt_platform`だけは簡易スラブで代替）。通常（無印）のみ著作し、`_close`は作らない。下表の寸法はUnity座標（+X=軌道から外向き、+Y上）で、レール踏面・軌道中心が基準。

| パーツ | 原点と配置 | 寸法・造形 |
|---|---|---|
| `lrt_platform` | 軌道中心線・レール踏面。右側用（Blender -X）で左側はXミラー。著作長4mを`maxTileLength: 0`で反復するため、モデル内を長手1m以下で分割する | 乗降縁X=1.35（車体半幅1.27+0.08）、デッキ上面Y=+0.30、幅W=1.2m（222/242）／2.0m（303/431）、側面の下端Y=-0.15（222/242/303）／-0.9（431）。内縁に白い縁石と点状ブロック帯、上面は舗装、外縁に防護柵（222/242/431。303は無し） |
| `lrt_platform_end` | デッキ端の断面中央（横位置=軌道中心+1.35+W/2）・レール踏面。+Zがデッキから外向き。左右対称でミラーしない | 上面はZ=0でY=+0.30から、222/242/303はZ=3.0でY=+0.01（レール踏面+0.01=路面+0.035。ホームの下を通る車線境界線の破線=路面+0.025〜+0.033を覆う）、431はZ=6.0でY=-0.475（スプライン基準面）まで下る。X±W/2、側面は各下端まで |
| `lrt_shelter` | デッキ上面・足跡中心。開放面が-X（軌道側）。右側は外縁に背を付け、左側はY軸180°回転 | 足跡X∈[-0.45,0.45]・Z∈[-2,2]。背面の2本柱と片持ち屋根（上面から約2.4m）、背面の板の前にベンチ。全バリアント共有（p222で著作） |

- 材質は既存のみ（PATH_CONCRETE・PATH_PAVING_STONE・PATH_YELLOW_BLOCK・PATH_METAL・PATH_WOOD・BD_WINDOW・BD_CONCRETE）。外部素材を取り込まない。
- 柵は外縁から0.075m以内、上屋の背面の柱・板は外縁から0.09m以上内側に置き、上屋を外縁に寄せても柵と重ならないようにする。
- 非公開の制作ツールにある`genesis-gallery/pipeline/jobs/build_lrt_paths.py`が著作元（ホーム部品・431道床を含む。303の舗装と設備は`build_mall_paths.py`）。exportの`--only`は部分一致なので、変更したものだけを指定する（例 `p222/lrt_platform,p222/lrt_shelter,p303/body,p303/lrt_pole,p431/body,p431/lrt_`）。`p431/body`は`body_elevated`にも一致する。
- 検証はバリデータ（lrt_track/lrt_wire/lrt_pole/lrt_platform/lrt_platform_end/lrt_shelterの原点・寸法。デッキ上面は材質別bboxで測る。p431のbodyは最上面が原点高さで全幅7.0mに届くこと）と`unity/Tests/Lrt/run.ps1`。レール位置、直立柱、カーブ、相互接続、FBXとラッパープレハブのGUIDに加え、実FBXとUnity定数の突き合わせ（303/431の舗装・道床の全幅12m/7mと最上面の幅、直線に敷いた通常・接写の描画幅と上面高さ、303の柱の足元±5.4m=`LrtRoadParts.MALL_POLE_OFFSET`と吊り金具±1.75m、ホーム部品の内縁・幅・上面・著作長、スロープの長さと先端の高さ=埋め込み軌道はレール踏面+0.01で車線境界線の破線の上端より高い・431はスプライン基準面）を確認する。

## 歩道の舗装と路面の外観

- 歩道の上面は、車道側から縁石・舗装・芝などの帯を並べる。Unity(`RoadEquipmentGenerator.SidewalkStrips`)は上向きの面を帯として読み、**縁石の隣の帯の中央に街路樹・街灯・電柱を立てる**。人が歩く帯はその外側に置き、縁石の隣の帯は植え升(1.0〜1.2m)が収まる幅にする。
- 帯の材質が `BD_GRASS` なら、接写のときに短い草が生える(`StreetDetail`)。
- 道路に沿って敷く材質(`Custom/PathPaving` の `_ALONG_PATH`)は、UV の U を Unity が距離(m)で上書きする。モデルには V だけを横断方向の実寸(m)で入れ、模様の周期は材質のタイリングで決める。
- 舗装の色と模様は、通常・接写・遠景で同じ材質にする。標準と歩道の違う外観は、遠景 `far`・`far_elevated` も外観のフォルダに置く(無いと遠くで標準の色に戻る)。
- 街路の外観の番号は、1〜3が橋の構造、4〜6が歩道の舗装。路面ごと変える外観は `body` を外観のフォルダに置くと、交差点もその材質になる。
- 著作・寸法・再生成は非公開制作ツールgenesis-galleryの `pipeline/jobs/road_looks.md` と `build_road_looks.py`。

## 歩行者モールの点設備

303/304/305の舗装・bench/bin/planter/advert/treeは非公開の制作ツール`genesis-gallery/pipeline/jobs/build_mall_paths.py`が著作する。304は幅12mの中央島、305は幅20mで中心から左右4mの2列、303は複線LRTの外側（±5.1m）に並べる小型設備。新設備は`bench_type`/`bin_type`/`planter_type`/`advert_type`の各`*_allowed`・`default_*`と個別Pathの0/1選択に従う。規約・位相・向きは `RoadEquipmentGenerator.cs` のコメント、検証はTests/Lrt/run.ps1。

## 送電線1101・1102

鉄塔pillar_capは通常と_closeを著作し、PowerLinePathがPathDrawContext.ResolvePrefab経由で選択する（Instantiate配置の例外）。大型は38m・3段二導体、小型は17m・3相。Farは鉄塔1基と1径間（120m）のたわんだ電線をまとめた`far`で、他のパスと同じく並べる。bodyは120m径間の制作見本で、実行時のたるみは支持点間に生成する。道路幅へ横縮小しない。共有ノードはPowerLineSupportが1基だけ表示する。著作・寸法・再生成は非公開制作ツールgenesis-galleryのpipeline/jobs/power_lines.mdとbuild_power_lines.py、実FBXのLOD・共有所有権の検証はunity/Tests/PowerLines/run.ps1。

`pillar_cap_far` は `far` の鉄塔部分を同じ原点で書き出す。詳細モデルをオフにしたときの近くの送電線に使い、電線は支持点間に簡略な形状で生成する。

## フェリー桟橋702

`model_type` が `pier` のバリアントは `PierPath` が描く。桟橋は水の上の端の水面の高さで水平に描かれ、船は中心線上に停まる。部品はどれも原点=中心線・水面で、敷設方向の右側だけの係船岸の上に実寸で著作する(幅の伸縮・横位置と高さの補正をしない。係船岸の天端の高さはモデルが持つ)。`body` は係船岸の一様な断面、`far` はその遠景で、係船岸の上の設備(`bollard`・`light`・`gate`・`office`・`parking`・`shelter`)は `PierPath` が1つずつ置く。規約と置き方の正は `PierPath.cs` のコメント、著作・寸法・再生成は非公開制作ツールgenesis-galleryの`pipeline/jobs/ferry.md`と`build_ferry_pier.py`、実FBXでの検証は `unity/Tests/Pier/run.ps1`。

## 貨物PF（463・464・465）

旅客のホームと同じ3パーツ構成（淵・動的デッキ・外縁）で、platform_widthは463=14・464=12・465=10m、16mタイル・長手1m分割。規約の正は旅客のホームと同じく `TrackPath.cs` のホームの部品のコメント。

- 電化線路の門型梁はホームをまたいで下弦がスプライン+6.27mを通るので、デッキ上の造形は6.1m以下に収める（コンテナは2段に積めない）。
- 島式結合で外縁（platform_wall）が省略されても残したい線路際の荷役設備（コンベヤ・シュート・積込架台）はplatformに、デッキ上の貨物はplatform_wallに置く。
- 道床・軌道・架線・高架用部品は461とメッシュ共有なので、461を作り直したら貨物PFのジョブも再実行する。
- 接写は同じジョブが`freight_platforms.CLOSE_PARTS`の`{part}_close`を著作し、通常とbbox（0.05m以内）・材質の組を揃える（ジョブがassert）。463は`platform_wall_close`だけで、`platform`は通常を使う。`build_platform_close.py`の対象ではない。
- 著作・寸法・再生成は非公開制作ツールgenesis-galleryの`pipeline/jobs/freight_facilities.md`と`build_freight_platforms.py`、実FBX・ホーム生成（通常・接写の解決）・架線とのクリアランスの検証は`pipeline/import_freight.ps1`。
