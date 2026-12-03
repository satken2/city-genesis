// パネルのテストではヒントバーへの送信を扱わないので、utils/hintbar を何もしないフックに差し替える esbuild プラグイン。
export const hintbarMock = { name: "hintbar-mock", setup(build) {
  build.onResolve({ filter: /\/utils\/hintbar$/ }, () => ({ path: "hintbar", namespace: "hintbar-mock" }));
  build.onLoad({ filter: /.*/, namespace: "hintbar-mock" }, () => ({ contents: "export function useHintbarText() {}", loader: "js" }));
} };
