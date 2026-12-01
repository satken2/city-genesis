# フェリー桟橋の検証

## 実行

```powershell
./run.ps1
```

Unity Editor・dotnet と、Unity が生成した `unity/Assembly-CSharp.csproj` が要る。

結果は `unity/Temp/PierQA` に出る(`result.txt`・`qa.log`・確認画像 `Captures/`)。合格すると、本編に無い部品(`p702` の FBX)の meta とミラープレハブを本編の `Assets` へ写す(既存の meta と GUID が食い違えば止まる)。
