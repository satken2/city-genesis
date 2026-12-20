# 建物の回帰検証

## 実行

- `./run-roadside-store.ps1 -Resorts` でビーチリゾートとリゾートホテルの各3外観を検証する。曲がった海岸と5種類の区画で部品の四隅の収まり、海の方角に応じた客室、棟の曲線、屋根材、階数と描画距離による違いを確かめる。公園と浜では接写時に園路の縁が地面になじむことも検査する。夜景はホテル・コテージ・飲食店の窓を撮影し、本編と同じ小物を分離する描画経路で窓の位置と通電・稼働率による点灯率を検査する。`unity/Temp/ResortQA` に結果と配置JSON、同じフォルダの `Captures` に外観の画像を出す。

- `./run-emergency-services.ps1` で病院・消防署・警察署の各2外観について、敷地の広さと斜辺に応じて本棟の輪郭が変わること、回転時の面積、車庫と玄関、平屋と上階の収まりを検証する。テスト用の部品寸法で本編の配置計画を呼び出す。結果は `unity/Temp/EmergencyServicesQA/qa.log` に出る。
- `./run-roadside-store.ps1 -Apartments` で集合住宅4種の全17外観を検証する。玄関から道路までの通路、前面・背面・側面の駐車列、狭い敷地や台形での収まり、回転時の枠数、通常表示と接写の部材を確認する。高層住宅で階数と屋上の広さに応じて架台とヘリポートが切り替わり、高級コンドミニアムは専用の屋上を維持することも確かめる。結果は `unity/Temp/ApartmentQA/result.txt`、画像は同じフォルダの `Captures` に出る。
- `./run-roadside-store.ps1 -Offices` でオフィスビル4種の全14外観を検証する。集合住宅と共通の検査に加えて、玄関脇の店先まで舗装が続くことを確認する。高層オフィスと専用の架台がある外観では梁の間の開口、清掃用レールと縁の高低差、材質と面数、屋上の広さに応じたヘリポート・階段室・設備の配置も検査する。結果は `unity/Temp/OfficeQA/result.txt`、画像は同じフォルダの `Captures` に出る。
- `./run-roadside-store.ps1 -Retail` で小規模商店・ショッピングモール・商業ビル・ビジネスホテルの全10外観を検証する。店先から道路への通路、モールの複数の駐車列と屋上スロープへの車路、ホテルの車寄せを確認する。結果は `unity/Temp/RetailQA/result.txt`、画像は同じフォルダの `Captures` に出る。

- `./run-unity.ps1`: 角パーツ(`*-c1.fbx`)がどの内角・向きでも両側の辺に沿うことと、フェンスのパーツの解決を、本編の `ModularBodyBuilder` で確かめる。
- `./run-generation.ps1`: 実FBXの多層躯体の生成結果と、生成時間・一時Mesh数を確かめる。
- `./run-crane.ps1` でクレーンの組み立てと旋回、遠景の造成・施設・ビルの足場と骨組みを確かめる。高層ビルでは進捗と描画距離ごとに床・手すり・防護ネット・作業灯とクレーンの位置を検査し、昼夜の画像を `unity/Temp/ConstructionCraneQA/Captures` に出す。
- `./run-open-space.ps1` で駐車場・駅前ロータリー・公園・運動公園などのオープンスペースの配置と描画を、さまざまな形の区画で確かめる。小学校と大学では棟に応じた校庭・通路・植栽の配置、スタジアムでは各表示距離の本体寸法と、多角形の敷地に生成した周回広場・出入口・植栽を検査する。スタジアムの画像は `unity/Temp/OpenSpaceQA/1093.png` に出る。
- `./run-collapsed.ps1`: 倒壊した建物の瓦礫の山が建物の高さに応じて広がること、接写の折れた柱が底面の中に立つこと、遠景が瓦礫の範囲を覆う板1枚であること、傾斜地で地形に沿うこと、生成時間を、本番の材質と URP の描画で確かめる。
- `./run-mine-yard.ps1`: 金属鉱山(露天掘り)を起伏のある土地に、採石場を山のふもとに、掘る前と掘った後の地形で組み立て、設備が前庭に収まること、受入口が掘る側を向くこと、散らした重機・岩が敷地に収まることを、実FBXと URP の描画で確かめる。生成時間の内訳(地面・道・設備)も `result.txt` に出す。合格すると、配置 JSON を隣の `genesis-gallery` リポジトリの `pipeline/layouts` へ写す。
- `./run-gas-station.ps1`: ガソリンスタンドを、最小の区画から大きな区画まで、ゆるい起伏と傾斜のある土地に組み立て、設備と小物が区画に収まること、給油場の区画が隙間なくつながること、区画が狭くなるにつれて売店が事務所・給油場だけへ変わること、配置の敷地が底面の正面の面する区画の辺から始まることを、実FBXと URP の描画で確かめる。生成時間も `result.txt` に出す。合格すると、配置 JSON を隣の `genesis-gallery` リポジトリの `pipeline/layouts` へ写す。
- `./run-roadside-store.ps1`: ロードサイド店を、コアの奥寄せの底面と土地区画の組(最小の区画・角地・不整形・傾斜地など)に、躯体と駐車場を合わせて組み立て、駐車場の敷地が接道辺から始まること、小物が区画に収まり建物に重ならないこと、どの区画にも駐車枠が引かれること、停まっている車が稼働率 0 で消え 1 で全部出ることを、実FBXと URP の描画で確かめる。部品は本編と同じく重みの表とミラープレハブ経由で引く。生成時間も `result.txt` に出す。
- `./run-farm-ground.ps1` は穀物農場・畑・牧場の全外観を傾斜地に組み立て、外観ごとの部品、最小区画の棟、作付けの範囲と縁、選択判定を実FBXと URP の描画で確かめる。立体の株は画質と距離による描画量の変化、詳細モデルの無効化、建物の退避・復元と非表示も検証する。同じ視点でホバーを切り替えても株が残り、個別フィルタや干渉色の表示中には株が隠れることを確認する。
- `./run-retaining-wall.ps1`: コアの整地の規則で整地した斜面(1m と 2m の地形の格子)に擁壁を立て、ひな壇・格子に斜めの辺・接道のない区画・凹や鋭角の角・大きな区画で面が平らに立つことと、地形が面から透ける割合を、本番の材質と URP の描画で確かめる。平地には立たないことも確かめる。

`run-generation.ps1` は `-OutputName baseline` で変更前の生成結果を保存し、変更後に `-BaselineDirectory <baseline の絶対パス>` を付けて実行すると生成メッシュの差を検査する。

PowerShell 7・Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。Unity の場所は csproj から求め、`-UnityExe` で指定もできる。

結果は `unity/Temp/` の `BuildingCornerQA`・`BuildingGenerationQA/<OutputName>`(既定は `current`)・`ConstructionCraneQA`・`OpenSpaceQA`・`CollapsedDebrisQA`・`MineYardQA`・`GasStationQA`・`RoadsideStoreQA`・`FarmGroundQA`・`RetainingWallQA` に出る(どれも `result.txt`・`qa.log`。生成は `timings.csv`、オープンスペースは PNG の見本と配置 JSON と、運動公園と公園の生成時間を比べた `timings.csv`、倒壊・鉱山の前庭・ガソリンスタンド・ロードサイド店・農地・擁壁は `Captures` に PNG も出す)。`run-open-space.ps1` は合格すると、配置 JSON を隣の `genesis-gallery` リポジトリの `pipeline/layouts` へ写し、本編に無い a3001〜a3004・a3008 のミラープレハブと meta を本編の `Assets` へ写す。
