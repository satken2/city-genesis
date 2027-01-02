---
name: genesis-building-parts
description: City Genesisの建物パーツ3Dモデル(壁・角・prebuilt等のFBX)をヘッドレスBlenderで制作・量産・検証するときに使う。「建物モデルを作って」「パーツをBlenderで作成」「モデルのバリデーション」「ギャラリーを更新」など、Assets/Models配下のFBXを新規作成・修正する作業では必ずこのSkillに従うこと。Unity側のメッシュ生成コードの話は genesis-building-geometry を使うこと。道路・線路のパーツ制作は genesis-path-parts を使うこと。
---

> **パス表記の基準**: 公開側のパスは `city-genesis` リポジトリのルート起点。`genesis-core/`・`genesis-gallery/` は別の非公開リポジトリのルートを示し、並置を前提としない。利用できる場合だけ実際の配置に読み替え、手元に無い場合は公開側で確認できる範囲を扱う。

# 建物パーツの制作・量産・検証

制作パイプラインは別の非公開リポジトリ `genesis-gallery` にある。利用できる場合は、その制作・検証ワークフローに従う。
手元に無い場合は、公開側で確認できる規格・命名規約・原本・FBXの置き場・Unity側の扱いを参照し、非公開ツールを使う手順は適用しない。実行できなかった検証は未確認として報告する。

以下の `pipeline/`・`validator/`・`out/` は `genesis-gallery` のルート起点で、制作ツールのコマンドもそのルートから実行する。引数に公開側のファイルを渡す場合は、実際の配置に応じた絶対パスを使う。

## 実行環境: Blenderがどこにあるかを最初に確認する

使用するOS・Blenderの配布形式・実行ファイルの場所を確認する。原本を開くのに必要なBlenderの版は [blender/README.ja.md](../../../blender/README.ja.md) に従う。

- 制作ツールと Bash が利用できる場合は `pipeline/blender_run.sh [args...]` を使う。以下の `blender_run.sh` の例も、利用環境に応じたBlenderの起動方法へ読み替える。
- Windowsで Microsoft Store 版を使い、実行ファイルを直接起動できない場合は、その環境に登録された実行エイリアスを使う。
- ランチャーが stdout/stderr を返さず、処理の完了を待たずに戻る場合は、スクリプト側でログファイルと DONE マーカーを書き、呼び出し側で完了を確認する。Windowsで制作ツールの `pipeline/windows_run.py` が利用できる場合は、そのラッパーを使う。
- Git Bashを使う場合、`--only "/middle"` のような先頭スラッシュの引数は MSYS のパス変換を受ける。先頭スラッシュを避けるか `MSYS_NO_PATHCONV=1` を付ける。

## 鉄則

1. **規約の正本はバリデータ(`genesis-gallery/validator/rules.py`)と、パーツを置く Unity のコードのコメント。** 制作前に必ず読む:
   - `docs/ja/geometries/F_建物メッシュの生成.md`(命名・外観バリアント・フォールバックの全体像)
   - `docs/ja/geometries/F1_建物メッシュの生成方式.md`(model_type別の違いと、工事中・倒壊時の描画)
   - パーツの原点・向き・寸法の前提: `unity/Assets/Scripts/MeshGenerators/Buildings/` の組み立てコード(`ModularBodyBuilder.cs`・`BuildingRoadAccess.cs`・`ExteriorStairBuilder.cs`・`ScatterLayout.cs` など)のコメント
2. **最小構成から始める。** パーツには壁・角・外階段など多数の種類があるが、**1つの建物で全種類を使うことは想定していない**。
   ユーザーが指定した特徴を表現できる最小限の種類だけで作り、追加指示があって初めて足す(下記「最小構成の原則」)。
3. **マテリアルは新規作成の前に必ず既存を探す。** 窓・アスファルト・コンクリートのような
   汎用材質は既存のものを流用する(下記「マテリアル共有」)。
4. **バリデータが全項目パスするまで「完了」と言わない。** エクスポートしたら必ず:
   ```bash
   python validator/validate.py <閾値フォルダ or FBX>
   ```
   error が1つでもあれば修正して再実行。warn は内容を確認し、意図的な逸脱
   (ピロティ等の意図した隙間など)でない限り解消する。
5. **量産は使い捨てプロセス。** 常駐Blenderは使わず、1ジョブごとに
   `blender_run.sh -b --factory-startup --python <script>` を新規起動する
   (前モデルのデータ汚染・名前衝突を防ぐ)。対話的な微調整だけMCP接続を使う。
6. **モデルのソース・オブ・トゥルースはカテゴリ別ライブラリ .blend**
   (`blender/{buildings,paths,props,vehicles,stations}.blend`)。
   原本は公開レポジトリ `city-genesis` 側にある。`genesis-gallery` を使う場合は、
   `library.py` の `LIBRARY` 定数がこの原本を指すことを確認する。`*.blend1` はコミットしない。
   1カテゴリ1ファイル+フルパス名のコレクション(例 `a200/0/base-w1`)で構成され、
   マテリアルはファイル内で実体1つに共有される。**新規制作・編集はこのファイルに対して行い**、
   `pipeline/library.py export --category buildings --only <パス>` でFBXへ書き戻す
   (エクスポート設定は `library.py` が再現する。ラウンドトリップ等価は検証済み)。
   FBXの置き場は `unity/Assets/Models/...`。Unity側のprefabミラーは
   `ModelPrefabGenerator` が生成するので触らない。

---

## 通常・接写モデルの作り分け（制作時に必ず確認）

LOD制作は**同じ建物を距離に応じて表現する作業**である。外観変更の指示がない限り、元の用途・構法・窓の寸法や間隔・主要な輪郭を保つ。専用の `a{id}` が無ければ、実際に使われている `b{bd_type}` のフォールバックも確認し、その通常モデルと組み立て外観を基準にする。

| 詳細度 | 制作方針 |
|---|---|
| Normal（無印、必須） | 建物の用途と輪郭が分かる最小限の造形。遠目に寄与しない桟・ルーバー・取付金物などは接写へ寄せる。通常の簡略化を依頼された場合は、元の意匠を保って削減する |
| Close（`{part}_close`、必要な部品のみ） | 実際の建物にある建具・設備・厚み・陰影を加える。同形のコピーを増やす必要はなく、差が不要な部品は無印へフォールバックさせる |
| Far（`far`、任意） | 建物全体を1体で著作する（マッシュアップの棟は `mashup-{model_prefix}-far`）。パーツの対・積み上げは無く、Unityが外形の箱（底面の外接矩形 × 階数×階高）へXYZとも引き伸ばす。マッシュアップの棟だけは底面を実寸のまま置き、高さだけを階数×階高へ合わせるので、通常モデルと同じ底面寸法・原点で著作する。原点のZ=0が接地面、向きは既成建物と同じ（Blender −Xが道路側）。モデル自身の材質で描くので、形と色の塗り分けを外観に合わせる。外観フォルダごとに置け、無ければ番号の小さい外観の `far` が使われる。階数はマスターの 最低 + (最高 − 最低) / 3 を四捨五入した階数で著作する。Unityは先端までを階数×階高へ縮めるので、屋根から高く突き出す塔屋は載せない。無ければ底面を押し出した箱。名所も同じ（`FarBuildingMeshBuilder.cs` のコメント）。外観を複数持つモジュラー建物の遠景は非公開制作ツールの `build_far_appearances.py` が外観ごとに作る |

- **用途に合う造形を選ぶ。** 工場の小窓を住宅のような大窓へ変えない。カーテンウォールには金属サッシなど、その構法に合う細部を使う。店舗階の庇と上階のガラス外壁を別々に判断し、庇・バルコニー・植木を全建物へ一律追加しない。窓前の転落防止柵と、床を持つバルコニーも区別する。形状追加が許可されていても、既存の特徴を無関係な意匠へ置き換えない。
- **配置回数を先に確認する。** 壁パーツは辺に沿って反復する。1棟に1か所の玄関・搬入口は原則 `entrance` にまとめる（頂点0→1の辺中央へ実寸で1回配置）。面ごとの差は `base/mid/top-w{index+1}` で表すが、`w1` は他位置へのフォールバックでもあるため、`w1` だけに搬入口を作っても正面限定にはならない。壁と入口の重なり・窓の切れも組み立て後に確認する。
- **文字・絵柄・壁の模様は形状にしない。** 看板や銘板の文字、広告・陳列などの絵柄、タイルや石の目地、板張り・波板・鎧戸の段は、細かなポリゴンで作らず画像で表す。形状にするのは、見下ろしの視点でも分かる大きさの凹凸(庇・窓台・手すり・看板の箱や枠)だけ。
  - 文字と絵柄は、書体で描いた共有アトラス(`BD_SIGN_ATLAS`・`BD_LABEL_ATLAS`)の升目を板1枚に貼る。升目は地色まで含めた1枚の看板なので、板を升目の縦横比で作り、周りの材質と色を合わせる作りにしない。ドットの字や、文字の形のメッシュを作らない。
  - 壁の模様は、その範囲の面の材質を「元の材質名_模様名」(例 `BD_STONE_BOND`・`SLOT_COLOR1_LINE`)に替え、升目の単位のUVを付ける。原本の模様付きの材質は元と同じ単色で、無彩色の画像は Unity の `.mat` が持ち、材質の色に掛かる(建物の色のスロットの面にもそのまま使える)。模様の種類は制作ツールの `wall_patterns.py` の表。
  - 新しい画像は `asset-credits` の出所・制作記録の規約に従う。
- **配置の互換性を保つ。** 原点、幅、階高、角の接続・リグを維持する。壁・玄関だけの前方張り出し例外と、その他のbbox一致は下記「知らないと事故る仕様」に従う。
- **単品検査だけで完了にしない。** 変更前／通常／接写を同じ建物サイズ・階数・視点で比較し、四面と屋根を確認する。接写で意味のある差があり、通常は軽く、LOD切替で建物の性格や配置が変わらないことを目視する。通常・接写の三角形数とUnity推定頂点数、検査結果を制作記録へ残す。バリデータの合格は意匠の妥当性を保証しない。

## 最小構成の原則

**必須は `mid-w1` ただ1つ。** これが無いと建物全体が白い箱になる。
逆に言えば、`mid-w1` だけ作れば全レベル(1階・中層・屋上)・全辺がそれで埋まり、
建物として成立する。他のパーツはすべて**特徴を足すためのオプトイン**である。

まず「ユーザーが言った特徴」を表現するのに必要なパーツだけを選び、それで組んで
プレビューを見せる。**言われていない差異のためにパーツを増やさない。**

| ユーザーの要求に含まれる特徴 | 足すパーツ |
|---|---|
| (何もなくても必須) | `mid-w1` |
| 屋根・屋上面の材質を指定したい | `ceil` |
| 角に柱・隅石・面取りなど独自の造作がある | `mid-c1` |
| 1階だけ違う(店舗ファサード、ピロティ、腰壁、高い天井) | `base-w1`(角も違うなら `base-c1`) |
| 屋上階だけ違う(パラペット、コーニス、後退した最上階) | `top-w1`(角も違うなら `top-c1`) |
| 正面と側面で意匠が違う | `mid-w2` 等(位置番号 = 頂点index+1。位置1がフォールバック先) |
| 玄関・車寄せ・アプローチ階段 | `entrance` |
| 外階段・立体駐車場の階間スロープ・外付けのエレベーターシャフト | 置く辺の `mid-stair{n}`（必要なら `base-stair{n}` / `top-stair{n}`）。配置の前提は `ExteriorStairBuilder.cs` のコメント |
| 屋上に塔屋・設備・看板 | `roofprop` |
| 敷地の地面を描きたい | `floor`(マスターが `draw_floor=yes` の建物のみ描画される) |
| 敷地を塀・柵で囲みたい | `fence-w1`(角も要るなら `fence-c1`)。形状は原点の線から内側(Blender +Y)に置く。Unityは区画の外周を少し内側へ引いた線に原点を並べる。正面の入口では柵が開く |
| 敷地の入口に門を置きたい | `gate`(原点=入口の中心・接地0。bbox の幅がそのまま柵の開口の幅。入口の決め方は `SiteEntryLayout.cs` のコメント) |
| 正面から入口まで通路を敷きたい | `trail`(柵と同じく X 方向に敷き詰める。原点は進む線上=Y中心) |
| 小屋(model_type HUTS)の棟・路地・草むら | 棟は `site_hut1` からの連番、棟の入らない隙間に置く物置は `site_storage1` からの連番(どちらも接写 `_close`・遠景 `_far`)。原点は水平外形の中心・接地0、玄関・戸は Blender −Y 側。家財を棟に焼き込み、路地または道路に向けて実寸で置く。路地 `lane` は長手が X、敷地の空き地に散らす草むらは `site_shrub1`。 |
| 敷地の空き地に植栽・車両・資材を散らしたい | `scatter1`, `scatter2`, …。犬小屋のように1棟に1個までの物は `scatter-single1`, … (配置の前提は `ScatterLayout.cs` のコメント。既存のプロップ・車両は `genesis-gallery/pipeline/jobs/scatter_parts.py` で写す。植え込み・庭木の葉は [[genesis-prop-parts]] の「樹木・植え込みの葉」に従う。接道側に空き地をまとめるならマスターの `building_shape=setback`) |
| モジュラー建物の敷地を駐車場にしたい(奥行きのある敷地の小規模商店) | 材質参照 `site_marking`(区画線。これがあると柵・散布パーツ・地面パネルの代わりに駐車場を描く)・`site_curb`・`site_grass`・`site_paving`、小物 `site_stop`・`site_bollard`・`site_light`、立て看板 `site_sign`(遠景 `_far` も)、番号付きの `site_car1`…・`site_clutter1`…・`site_shrub1`…・`site_tree1`…。原点・外接箱の扱いは供給処理施設と同じで、車は車体の前を Blender -Y にする。門 `gate`(幅は柵の開口 6m)を置くと外周を `fence-w1` で囲んで出入口が門1か所になり、脇に守衛所 `site_guard` が立つ。トラック `site_lorry1`…(大きい車から番号を振る。車と同じ向き)を置くと正面の前が荷さばき場になる(工場2013・町工場2004)。車輪の案内柵 `site_dock`(奥の縁が荷捌き場に接する)も置くと、玄関の前を除いた正面の端から端までがトラックの着く場所になる(運送業者1041)。配置の前提は `OpenSpaceLayout.Lot.cs` のコメント |
| 敷地の全体を小屋などで埋め尽くしたい(区画の形が変わる建物でも配置が動かない) | `fill1`, `fill2`, …(遠景は各 `fill{n}_far`。配置の前提は `FillLayout.cs` のコメント) |
| 供給処理施設(変電所・配水場・下水処理場・ゴミ処理場)の設備・小物 | 設備は `site_{名前}`(接写 `_close`・遠景 `_far` を同じ原点・底面で持てる)、小物は `site_pipe`・`site_light`、門は `gate`、柵は `fence-w1`。原点は底面の中心で、外接箱がそのまま置き場の寸法になる。置かれる部品名と並び方は `OpenSpaceLayout.Facility.cs` のコメント |
| ゴミ捨て場の計量所と、山の上に置く重機・ごみ | 山そのものは地形なので作らない。計量所 `site_office`(遠景 `_far`)、重機 `site_compactor`・`site_loader`・`site_truck`・`site_excavator`、下ろしたごみの小山 `site_heap1`…、散らかった物 `site_clutter1`…(いずれも遠景なし)。斜面に沿って傾けて置くので、小山の裾は地中へ延ばす。材質参照は `floor`・`site_garbage`(ごみの地表)・`site_yard`(かぶせた土)・`site_gravel`(道)。原点・外接箱の扱いは供給処理施設と同じ。配置の前提は `OpenSpaceLayout.Landfill.cs` のコメント |
| 露天掘り(金属鉱山)・採石場の設備と、散らす重機・岩・資材 | 遠景 `_far` を持つ設備は、露天掘りが `site_crusher`(破砕プラント)・`site_conveyor`(山の上を通る搬送コンベヤ1スパン)・`site_stockpile1`…(製品の山。番号順に使う)・`site_rom`・`site_office`・`site_workshop`、採石場が `site_plant`(破砕・ふるいのプラント)・`site_office`・`site_pond`・`site_stockpile1`…。向きと位置をばらして散らす部品(遠景なし)は、車両 `site_truck`・`site_loader`・`site_excavator`・`site_drill`・`site_pickup`、岩 `site_rock1`…、ずりの小山 `site_heap1`…、資材 `site_clutter1`…。門 `gate`、柵 `fence-w1`、未舗装の構内道路の材質参照 `site_gravel`。原点・外接箱の扱いは供給処理施設と同じで、車両は車体の前後を X にする。受入口の向き、ふるい塔の位置、搬送コンベヤの長さなど配置が頼る寸法は `OpenSpaceLayout.Facility.cs` の露天掘り・採石場の箇所のコメント |
| ガソリンスタンドの給油場・売店と、置く小物・停まっている車 | 遠景 `_far` を持つ設備は `site_canopy`(給油場1区画: 屋根・柱・アイランド・給油機2基。屋根の側面は帯を持たず、前後左右に隙間なく連ねる)・`site_store`(売店。出入口は正面の中央)・`site_office`(事務所)・`site_sign`(価格看板)。`site_fascia` は屋根の縁の帯1区画分で、原点を帯の真下の地面に置き、両端を厚みのぶんだけ区画より長くする。小物(遠景なし)は `site_fill`(注油口のふた)・`site_vent`・`site_air`・`site_dumpster`・`site_bollard`・`site_stop`・`site_light`、売店の前の物 `site_clutter1`…、植え込みの `site_shrub1`…・`site_tree1`…、車 `site_car1`…・`site_tanker`(車体の前後を Blender の Y にする)。材質参照は `floor`・`site_pad`(給油場の土間)・`site_joint`(土間の目地)・`site_paving`・`site_curb`・`site_grass`・`site_marking`。原点・外接箱の扱いは供給処理施設と同じ。区画の間隔や車の停まる位置など配置が頼る寸法は `OpenSpaceLayout.GasStation.cs` と `OpenSpaceLayout.Lot.cs` のコメント |
| 設備どうしがつながる工場(火力発電所・製鉄所・化学工場・コンクリート工場)の設備と、設備の間に渡す部品 | 設備は `site_{名前}`(接写 `_close`・遠景 `_far`)で、原点・外接箱の扱いは供給処理施設と同じ。連ねる設備(`site_turbine`・`site_switchbay`・`site_cooling`・`site_mill`・番号付きの `site_bay1`…)は妻壁を平らにして隙間なく並ぶ幅で作る。積む設備(`site_column_base`・`_mid`・`_top`)は Z=0 を下の段の天端に合わせる。引き伸ばす設備(原料の山 `site_ore1`…)は X がヤードの長さへ伸びる。渡す部品(`site_rack`・`site_rackbridge`・`site_branch`・`site_pipe`・`site_cwpipe`・`site_wire`・`site_duct`・`site_conveyor`・`site_belt`・`site_screw`・`site_rail`・`site_gasmain`・`site_gaspipe`)は X に長く、原点は長さの中央、Z=0 が渡す線。Unity が X だけ伸縮して並べ、傾きはせん断で付けるので、両端の断面をそろえ、支柱は長さの中央に置く。継ぎ目の脚 `site_trestle` は高さだけ伸縮される。遠景にも描く渡す部品(煙道・コンベヤと脚)だけ `_far` を持つ。設備の接続口の位置と高さ(煙道口・装入室の床・ガスの口・スクリューの口など)は `OpenSpaceLayout.Works.cs` の定数と合わせる。駐車場(`site_marking`・`site_stop`・`site_car1`…)、資材置き場(`site_gravel`・`site_clutter1`…と重機 `site_truck`・`site_loader`・`site_crane`・`site_pickup`)、芝生(`site_grass`・`site_tree1`…・`site_shrub1`…)の部品は、建物のまわりの駐車場・露天掘りと同じ扱い。車体が X に長い車両は貨車 `site_wagon1`…・機関車 `site_loco`・トーピードカー `site_torpedo`・ミキサー車 `site_mixer` |
| 水源の施設(取水施設 model_type WATER_INTAKE・地下水ポンプ WELL_FIELD・海水淡水化プラント DESALINATION)と石油パイプライン受入基地(OIL_TERMINAL)・タンカー埠頭(TANKER_TERMINAL)の設備と管 | 設備は `site_{名前}`(接写 `_close`・遠景 `_far`)で、原点・外接箱の扱いは供給処理施設と同じ。地上の管 `site_pipe`(X に長い渡す部品。Z=0 が地面で、管の芯の高さを全部品でそろえる)、合流点の弁 `site_valve`(十字の短管が管の端を覆う)。取水施設は、取水塔 `site_tower`(Z=0 が水面で、塔身を水底まで深く伸ばす。正面=沖、背面の縁の中央に管理橋が着く)、管理橋 `site_bridge`(X に長い渡す部品。Z=0 が床)、ポンプ場 `site_pump`(正面=水際。正面の縁の中央に管理橋、背面の縁の中央に管の出口)、導水管が地中へ潜る所 `site_riser`(管は背面から来る)。地下水ポンプは、井戸 `site_well`(吐出口が正面側にあり、列の集水管がそこを通る)、ポンプ棟 `site_pump`(両方の妻壁の中央に管の貫通口)、配水池 `site_tank`(流入の継手が Blender の +X、流出管が反対側)、制御盤 `site_panel`、門 `gate`・柵 `fence-w1`・芝生と木。海水淡水化プラントは、取水施設と同じ `site_tower`(沖の取水口)・`site_bridge`(桟橋。杭の橋脚を長さの中央に持つ)・`site_pump`(海水ポンプ場)に、配管の通りへ背面(Blender +Y)の土間の縁の口でつながる設備 `site_main`・`site_filter`・`site_tank`・`site_silo`、口を持たない `site_transformer`・`site_office`、水際に置く放流口 `site_outfall`(正面=水)、2本組みの管 `site_pipe`・合流点の弁室 `site_valve`・`site_riser`。石油パイプライン受入基地は、海水淡水化プラントと同じ並べ方で、`site_tower`(沖の立ち上がり台)・`site_bridge`(配管桟橋)・`site_pump`(受入ステーション)と、背面の縁の中央に口を持つ `site_tank`・`site_main`・`site_shed`・`site_filter`・`site_flare`、口を持たない `site_office`・`site_transformer`。タンカー埠頭は、同じ並べ方の海側を、ローディングアームの台 `site_jetty`(Z=0 が水面、原点は床の中心で、正面の縁が船の着く線)・`site_dolphin`・`site_mooring`・渡り廊下 `site_catwalk`(X に長い渡す部品)に替え、桟橋の部品も遠景 `_far` を持つ。接続口の位置と高さは `OpenSpaceLayout.Water.cs` の定数と合わせる |
| 原子力発電所(model_type NUCLEAR_PLANT)の設備と、水際に渡す部品 | 設備は `site_{名前}`(接写 `_close`・遠景 `_far`)で、原点・外接箱の扱いは供給処理施設と同じ。発電ユニット `site_reactor`(正面=海にタービン建屋、背面側に主変圧器の端子)、取水口 `site_intake`・放水口 `site_outfall`(正面=海。前半分が水の中に入る)、防波堤の先端 `site_beacon`(Z=0 が水面)、陸側の `site_switchbay`・`site_office`・`site_tank`、門 `gate`・柵 `fence-w1`・駐車場・芝生の部品。沿岸の区画は整地されず、狭い敷地ではユニットが海へ張り出すので、水際の設備と発電ユニットの土台は深く伸ばす。渡す部品は、防波堤 `site_breakwater`(Z=0 が水面)・防潮堤 `site_seawall`・消波ブロック `site_armor` で、X に長く、正面(Blender -Y)が沖を向く。防波堤と防潮堤は長さの両端をちょうど断面で切り、端の面も張る。接続口の位置と高さは `OpenSpaceLayout.Nuclear.cs` の定数と合わせる |
| 港(model_type PORT)の施設・荷役設備・ヤードの荷 | 道路側の施設 `port_building`(道路への間口の目印を持つ)、水際の荷役設備 `port_crane`(原点=水際の線・岸壁の天端、Blender -Y が海。X の幅が並ぶ間隔、陸側の奥行きが荷を置かない帯になる)、岸壁の縁 `port_quay`(X の長さの刻みで並ぶ。クレーンのレールも敷ける)、ヤードの照明塔 `port_light`(原点=柱の中心。天端が光源。`b128` に置くと港で共有する)、ヤードの荷 `port_container1`…(段積み)・`port_cargo1`…(1つずつ並べる)・`port_heap1`…(隣と裾を重ねるばら荷の山)のどれか1種類。接写 `_close` と、施設・荷役設備・コンテナ・山は遠景 `_far` を同じ原点で持てる。配置の前提は `PortLayout.cs`・`PortBuildingMeshBuilder.cs` のコメント |
| 市民広場(model_type PLAZA)の旗竿と外周の小物 | 旗竿 `site_flagpole`(掲揚台ごと1部品。旗の面は材質 `SLOT_CITY_FLAG` で、UV 0〜1 の枠に市旗が貼られる。旗を含む外接箱を原点について対称に保つ)、植え込みます `site_planter`(正面=広場の内側)・`site_bench`・`site_light`。材質参照は `floor`(敷石)・`site_paving`(帯)・`site_joint`(目地)。原点・外接箱の扱いは公園の部品と同じ。配置の前提は `OpenSpaceLayout.Plaza.cs` のコメント |
| 車両基地(model_type RAIL_YARD)の検修庫と線路の脇の部品 | 軌道・架線・架線柱・門型梁は路線の部品(`p{path_variant}`)を使うので作らない。検修庫は1線×6mの升目 `yard_shed` と `yard_shed_side`・`yard_shed_front`・`yard_shed_rear`(どれも遠景 `_far`)、線路の脇は `yard_stop`・`yard_walk`・`yard_washer`。Z=0 は軌道の部品の原点(地面から0.22m上)、Blender -Y が引き込み線の向き。管理棟 `site_office1`…(大きい順。遠景 `_far`)・資材 `site_clutter1`…・駐車場・投光器 `site_floodlight` は供給処理施設と同じ扱い。材質参照の `site_ballast` を持たない基地は道床を描かない。配置の前提は `RailYardLayout.cs`・`RailYardBuildingMeshBuilder.cs`・`OpenSpaceLayout.RailYard.cs` のコメント |
| 切妻/片流れ屋根の妻壁の材質 | `generic-wall` |
| 建設中の現場の天面に立つ骨組みを、その建物だけ変えたい(木造の軸組など) | `frame-column`・`frame-beam`。無ければ `common` の鉄骨。柱は原点=柱脚の中心、梁は X がスパンで原点=スパン中央の真下の床。梁の著作長さが柱の間隔になり、高さは実寸のまま置かれる(配置の前提は `ConstructingBuildingMeshBuilder.cs` のコメント) |
| 既成建物(model_type PREBUILT)の建設中の姿 | `construction-prebuilt`(その建物のフォルダに置く実寸の1体。原点と向きは完成時の `*-prebuilt` と同じで、足場・養生・仮設のクレーンまで含めて1つに作る。造成のあと完成まで同じ姿で描かれ、無い建物は完成まで土と重機のまま。置き方は `ConstructingBuildingMeshBuilder.cs` のコメント) |
| 農場(穀物農場・畑・牧場。model_type FARM)の作付け・棟・農機・家畜 | 外観のフォルダは敷地の中身ごとに分け、Unity はそのフォルダにある部品だけを使う(番号の小さいフォルダの部品を借りない)。作付けは見本 `site_crop`(形は描かれず、天面の材質が作付けの面、高さが作付けの高さ、幅が列の間隔になる。高さ0.15m未満は地面に沿う面だけになる)・縁の側面の材質参照 `site_crop_side`・接写で列と縁に立てる穂や葉の板 `site_ears`(X に長い板1枚。長さが抜き画像の1周、高さが板の高さ)。棟は大きい順に番号を振る `site_house1`…(妻の戸口が Blender -Y。接写 `_close`・遠景 `_far`)、棟の立つ地面の材質参照 `site_yard`、作業場の農機 `site_machine1`…と小物 `site_clutter1`…、放す家畜 `site_animal1`…(1頭ずつ。頭が Blender -Y)、転がすロールベール `site_bale1`…、放牧地の門 `gate`(幅は柵の開口 6m)・柵 `fence-w1`・小屋 `site_shed`。原点・外接箱の扱いは供給処理施設と同じで、接写・遠景は近景と同じ原点で持つ。作付けの面の UV と配置の前提は `OpenSpaceLayout.Farm.cs` のコメント、画像の割り付けは制作ツールの `farm_textures.py` |
| 庭・太陽光発電所など地面アセット(MODEL_MODULAR_GROUND) | `tile`(建物本体は一切描かない) |

### 既存アセットの実例(これが現実的な規模感)

```
a1054 太陽光発電所  1個  tile
a1003/0 牧場(放牧地) 7種  fence-w1 gate site_shed site_animal1..4 (+ _close・_far)
a2007/a2012         4個  mid-w1 mid-c1 top-w1 top-c1
b8                  6個  mid-w1 mid-c1 ceil floor entrance roofprop
a200  初等学校     11個  base-w1 base-c1 mid-w1 mid-w2 mid-c1 top-w1 top-c1
                          ceil floor entrance roofprop
```

最大の a200 でも11個。**4〜6個が標準的な落としどころ**と考えてよい。

### 増やすときの順序

1. まず最小構成で作り、`build_gallery.py` で組み立てプレビューを出してユーザーに見せる
2. ユーザーの追加指示(「1階を店舗にして」「角に柱がほしい」)を受けて、その特徴に
   対応するパーツだけを足す
3. 足したパーツは既存パーツとマテリアル・寸法の整合を取る
   (特に同一レベルの壁と角は**著作高さを揃える**。プログラムは補正しない)

---

## 外階段・階間スロープの制作

- モジュラー建物の任意パーツで、**辺ごとに** `{base|mid|top}-stair{n}` を置く。位置番号nは壁 `w{n}` と同じ辺(頂点n−1→n)で、正面は`stair1`、正面から3番目の辺(頂点2→3)は`stair3`。`mid-stair{n}`がその辺の有効化スイッチで、base/top欠落時は同じ辺のmidへフォールバックする。**位置番号のフォールバックはしない**(無印の`mid-stair`や`stair1`は他の辺に使われない)。横に反復せず各階1個、XZは実寸。Yは壁・角と同じく中層だけ伸縮し、base/topは実寸。
- **原点は元のフットプリントのその辺の終点（`stair{n}`なら頂点n、0始まり）・各階の床面**。Blender **−Xを辺の終点から始点へ向かう方向、+Yを建物内側、Zを高さ**として著作する。水平位置を自動で中央へ寄せない。中央寄せなどは原点を動かさずメッシュを−X側へずらす（固定距離なので任意辺長の中央を保証するものではない）。
- 1段の高低差は同じ閾値の`mid-w1`の著作高さに合わせる。中層のY倍率は`階高 / mid-w1の高さ`で、階段の手すり込みbbox高さは使わない。base/topは対象建物の階高に合わせる。終端の踊り場、開口周囲の手すり・扉もパーツ側で作る。
- 元の占有輪郭は本体＋階段の領域として保持する。Unityはその辺の3レベルのパーツの最大奥行きだけ**その辺全体**を後退させ、壁・床・屋根・エントランスを同じ描画輪郭で作る。階段の水平範囲に重なる本体の壁を省略する。経済用polygon・床面積・クリック用占有コライダーは変更しない。`stair1`を置くとエントランスは後退した本体の正面に付く。
- パーツの水平範囲が元の輪郭へ収まらない、後退で本体が潰れる・自己交差する、先に採用された辺(辺0から順に判定)の階段と重なる場合は、その辺の階段もセットバックも省略する。隣り合う2辺に置くなら角の付近で重ならない幅にする。SHAPE_FULL・地面用途・既成建物には適用しない。Closeは同じ原点・bbox、Farは既存の専用モデル／簡易形状を使う。
- 階段以外にも使える(正面のガラス張りエレベーターシャフト等)。戸建て2000は背面`stair3`の附属棟(デッキ・下屋と2階バルコニー・サンルーム・ポーチ)、集合住宅2001/200は背面`stair3`の鉄骨の外階段、立体駐車場3005は正面`stair1`のスロープに使う。省かれた本体の壁の代わり(埋め壁)を各階の部品が持ち、窓の見込みが奥行きを越えないよう手前に置く。2階建てまでの建物でも有効化のため `mid-stair{n}` を置く。
- 単品に加えて、実FBXで辺の終点原点・回転・台形・狭い敷地・複数階・床と踊り場の接続・開口・占有範囲の維持を確認する。立体駐車場3005の実例は16×6.4m、3m高低差の折り返し式。制作・検証ジョブは非公開`genesis-gallery`の`build_parking_garage.py` / `import_parking_garage.ps1`。

## マテリアル共有

マテリアルは**名前の一致**だけを起点に共有される(P_マテリアル共有とエクスポート.md)。
同じ材質に別名を付けると、Unity側で別マテリアル・別テクスチャとして増殖する。

### 手順

1. **作る前に既存を検索する**:
   ```bash
   python pipeline/materials.py 窓 WINDOW    # キーワード検索
   python pipeline/materials.py --used-by a200   # 似た建物が何を使っているか
   python pipeline/materials.py             # 全一覧(使用箇所の多い順)
   ```
2. **使えそうなものがあれば必ずそれを使う。** 窓・アスファルト・コンクリート・金属・
   白壁のような汎用材質は、たいてい既存で足りる。よく使われている代表例:
   `BD_WHITE_WALL` `BD_CONCRETE` `BD_METAL` `BD_WINDOW` `BD_WINDOW_LIGHT`
   `BD_BRICK_WALL` `BD_BLUE_ROOF` / 道路系は `PATH_ASPHALT` `PATH_CONCRETE`
   (`BD_CONCRETE` の面は、接写の建物本体では Unity がパス共通のコンクリートのテクスチャで描く。色は元のまま。
   打ち放しのコンクリートに見せたくない面には使わない)
3. **ライブラリ .blend 内では既存マテリアルデータブロックをそのまま参照する**
   (`obj.data.materials.append(bpy.data.materials["BD_WINDOW"])`)。
   新規に同名で作り直すと `.001` が付いて共有が壊れる。
4. **本当に新しい材質のときだけ新規作成する。** 命名は接頭辞の名前空間
   (建物=`BD_*` / 道路・パス=`PATH_*` / プロップ・車両=`PROP_*`)+用途が分かる名前。
   カテゴリを跨いだ**再利用**は共有として正当(駅舎が `BD_*` を使う等)。
5. `.001` 系サフィックスは残さない(バリデータが `material-suffix` で検出)。

建物ごとの色(カラー1・カラー2)で塗る面には、台帳の `SLOT_COLOR1`・`SLOT_COLOR2` を使う。カラー1のパレットは広い面に塗っても落ち着く白・ベージュ・茶、カラー2は黒などの濃い色も含むので、外壁の地のような広い面はカラー1、手すり・枠・パネルなど部分の部材はカラー2にする。ガラスや、素材の色が外観の要になる面は塗らない。塗りにくい外観は片方だけ、または塗らなくてよい。

---

## ツール一覧 (genesis-gallery/)

| ツール | 用途 |
|---|---|
| `pipeline/blender_run.sh [args...]` | Bashが利用できる場合のヘッドレスBlender起動ラッパー(必要な環境変数を設定)。GPUが使えない環境ではCycles CPUでレンダリングする |
| `pipeline/library.py build/export` | ライブラリ.blendの構築(FBX取り込み)とFBX書き戻し |
| `pipeline/materials.py [検索語]` | 既存マテリアルの一覧・検索(共有先を探す) |
| `pipeline/jobs/build_sign_atlases.py` | 看板・銘板の絵柄アトラスを書体で描く(割り付けと意匠は `sign_atlas.py`) |
| `pipeline/jobs/build_wall_patterns.py` | 壁の模様の画像と、模様付きの材質・絵柄アトラスの Unity の `.mat`・FBX への割り当てを書く(Blender内実行。FBXの書き出し後に実行する) |
| `validator/validate.py <対象>` | 規約バリデータ。exit 0=合格。`--json` でレポート出力 |
| `pipeline/build_gallery.py` | ギャラリー差分ビルド(GLB+サムネ+組み立てプレビュー+検証+manifest) |
| `pipeline/blender_scripts/batch_process.py` | FBX→inspect JSON/GLB/サムネのバッチ処理(Blender内実行) |

**ギャラリーは自動更新されない。** モデルを変えたら `build_gallery.py` を明示的に実行する
(差分ビルドなので変更分だけ再生成される)。

## 制作の標準手順

1. 対象建物の master.yaml (`agent_master` の `model_type`・`bd_type`・`draw_floor`) と、
   似た既存建物のパーツ構成を確認する
2. **最小構成のパーツ種類を決める**(上記「最小構成の原則」)。迷ったら少ない方に倒す
3. **使うマテリアルを決める**(上記「マテリアル共有」。既存優先)
4. Blender用のPythonスクリプトを書き、**ライブラリ .blend を開いて**パーツのコレクションを
   追加・編集する(`blender_run.sh -b --factory-startup --python <script>` で実行。
   スクリプト内で `bpy.ops.wm.open_mainfile(filepath=ライブラリ)` → 編集 → 保存)。
   オブジェクトの回転・スケールは適用済みにする
5. `pipeline/library.py export --category buildings --only <コレクションパス>` でFBX化
6. `validator/validate.py <閾値フォルダ>` → 全パスまで修正ループ
7. `pipeline/build_gallery.py` でギャラリー更新 → 起動したギャラリーのURLでユーザーが目視確認
8. ユーザーの追加指示があればパーツを足して2〜7を繰り返す
9. **マスターデータの更新が必要か判定し、必要なら反映する**(下記)
10. 承認後、必要ならUnityを利用できる環境でprefab生成・実機確認を依頼する。Windowsデスクトップ版の連携を確認する場合はWindows環境で行う

---

## モデルを作った後: マスターデータの更新

パーツを作っただけでは反映されない設定がある。**モデル作業の最後に必ず下表を確認し、
更新が必要なら [[master-data]] Skill に従ってGoogleスプレッドシートを更新する。**
`master.yaml` は編集禁止の自動生成物なので、**yamlを直接書き換えてはいけない**
(次の再生成で消える)。シート更新 → 対応する取り込み手順で再生成 → `git diff` 検証、
の順で進める。書き込み権限が無ければ、変更するセルと値を表にしてユーザーに依頼する。

| 何をしたか | 更新するマスター項目(タブ: agent_master) |
|---|---|
| 新しい建物のパーツ一式を作った | `model_type`(1=FLAT/2=HOUSE/3=GABLE/4=GROUND/5=PREBUILT/6=PORT/7=MASHUP/8=SHED/9=RAIL_YARD/13=OPEN_PIT/14〜17=供給処理施設/18=QUARRY/19=GAS_STATION/20=HUTS/21=PLAZA/22〜26=設備どうしがつながる工場/27=FARM/34=LANDFILL/35=OIL_TERMINAL/36=TANKER_TERMINAL)。未設定だと意図した組み立て方にならない |
| `floor` パーツを作って地面を描きたい | **`draw_floor=yes`**。パーツを置くだけでは地面パネルは描画されない(オプトイン) |
| 屋根の形を変えた(切妻/片流れ/寄棟にした) | `model_type` を 3 / 8 / 2 へ |
| 階高に合わせてパーツを作った/階高を変えたい | `height_per_floor`(既定4.0)。パーツの著作高さとずれると隙間・めり込みが出る |
| `b{bd_type}` フォルダにパーツを置いた | その建物の `bd_type` が該当ビットか確認(フォールバック先が変わる) |
| マッシュアップのサブ建物を作った | タブ `subbuilding_master` の `model_prefix`(パーツ名 `mashup-{model_prefix}-*-prebuilt` と一致必須)・width/height/floors/count。width/height は専有するセル数で、モデルはセル(共有定数 `MASHUP_CELL_SIZE`)より小さく作り、余りを棟どうしの隙間にする。対応する取り込み手順で再生成する |

### スプレッドシート以外に必要な再生成

- **新しく `a{id}` フォルダを作った場合**は `unity/Assets/Resources/Config/agent_model_config.yaml`
  の再生成が要る(非公開コア側の設定生成手順)。ここに定義が無いと
  Unityは `a{variant}` ではなく `b{bd_type}` のパーツを見に行く。
  このスクリプトは `Resources/Models/Buildings/` のprefabを走査するため、
  **Unityでprefabを生成した後**に実行する必要がある。
- **閾値フォルダを消した・付け替えた場合**は、再生成の前にUnityの `Tools/Model Prefabs/Delete Orphans`
  で旧閾値のミラーを消す。FBXを `.meta` ごと移した旧閾値のミラーは移動先のFBXを参照したまま読めるので、
  その閾値が外観として選ばれ続ける。生成器の `variants` にも旧閾値のフォルダが載る。

## バリデータが検査すること(=機械化済みの規約)

命名規則 / mid-w1の存在(白い箱防止) / 同一レベルの壁・角の高さ揃え /
XZ実寸0.3m未満の単位間違い疑い / スケール未適用 / スキン角パーツのボーン名
(`Bone`=Blender +X側, `Bone.001`=+Y側)と頂点グループ、腕との対応(`corner-bone-arm`: ボーン順の先頭が `Bone`、
各腕の先端を担当ボーンが動かすこと) / prebuiltの原点(XZ中心。Y=0が接地基準で、
底面は地中へ延ばしてよいが0より上に浮くのは禁止) /
閾値フォルダ名 / マテリアル命名(接頭辞BD_/PATH_/PROP_と.001サフィックス検出。
建物以外のカテゴリはマテリアル検査のみ実施)。
検査ルールの実体は `genesis-gallery/validator/rules.py`。
**規約を新たに知った・増やしたら rules.py に追加すること**(それが規約の実質的な正本になる)。

## 知らないと事故る仕様

- **接写での造形追加は配置寸法を守る。** 壁（base/mid/top-w）と玄関だけは、Blender -Yへ最大1.5mの追加張り出しを許可する。庇・看板・バルコニーを付けても幅X・高さZ・背面+Y・原点は維持する。壁の奥行きは配置に使われず、玄関は原点へ実寸配置されるため。角・既成・タイル・塔屋は全bboxを一致させる。マテリアルは既存ライブラリの同名実体を共有する。バリデータはこの例外を建物だけに適用する。

- **UnityはモジュラーパーツのFBXノード変換を無視する**(壁・角・fence・roofprop・
  entrance・tile)。sharedMeshのジオメトリローカル座標を直接TRSで配置するため、
  in-place著作のノード位置は実行時に消える。壁はメッシュX範囲のスロット合わせで
  再基準化されるので原点ずれも実害なし。roofpropは
  **モデル原点が屋上面に置かれる**(ジオメトリを原点付近・接地0で著作すること)。
  ただし **prebuilt/mashup/port_crane はノード変換込み**で結合され原点基準で積まれるので
  原点規約(XZ中心、Y=0が接地基準)が実害を持つ。
  地形の凹凸対策として底面をY=0より下(地中)へ延ばすのは正当な作法。
- **角のボーンは腕との対応まで合わせる。** Unityは名前ではなく `bones[0]` を +halfDiff、`bones[1]` を
  −halfDiff だけ回す。Blenderで `Bone`(先端+X)を先に作り、+X腕(送り側)の頂点を `Bone`、+Y腕を `Bone.001` に
  割り当てると `bones[0]=Bone` になり、直角でない角で腕が正しく開く。逆に割り当てると90°の見本では
  正常に見えるまま、台形の底面で角が閉じて壁から外れる。バリデータの `corner-bone-arm` が、取り込んだFBXの
  ボーン順と各腕の先端付近の頂点のウェイトでこの対応を検査する(先端は担当ボーンが平均0.9以上。連続ウェイトで
  混ぜるのは対角線付近だけにする)。実際の開き方と壁との継ぎ目は、直角でない底面の実Unity組み立てで確かめる
  (例: 非公開制作ツールの `genesis-gallery/pipeline/import_office_variants.ps1`)。
- mid レベルだけY方向スケールされる。base/top は著作高さのまま描画され、
  階高とずれると隙間/めり込みが出る(プログラムは補正しない)。
- 壁パーツの**ローカルX軸が辺の長さ方向**。ここを間違えると敷き詰めで細片に潰れる。
- `ceil`/`floor`/`generic-wall` はマテリアル参照専用で形状は描画されない。
- `mid-prebuilt` には必ず1フロア分だけ入れる(Array適用済み複数階は全体が1階分に潰される)。
- 角パーツは建物単位のオプトイン。無ければ角を描かず壁が辺の端まで敷かれる(破綻しない)。
