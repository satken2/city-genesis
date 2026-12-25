// パネルのテストではヒントバーと編集中の報告の送信を扱わないので、utils/hintbar と hooks/useWindowEditing を何もしないフックに差し替える esbuild プラグイン。
export const hintbarMock = { name: "hintbar-mock", setup(build) {
  build.onResolve({ filter: /\/(utils\/hintbar|hooks\/useWindowEditing)$/ }, () => ({ path: "hintbar", namespace: "hintbar-mock" }));
  build.onLoad({ filter: /.*/, namespace: "hintbar-mock" }, () => ({
    contents: "export function useHintbarText() {}\nexport function useReportEditing() {}", loader: "js",
  }));
} };
