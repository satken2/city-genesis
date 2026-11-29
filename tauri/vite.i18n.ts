/** 分野別の翻訳を言語単位にまとめ、配布版の各 WebView が必要な言語を一度に読み込めるようにする。 */
export function translationChunk(id: string): string | undefined {
  const language = /\/src\/i18n\/([^/]+)\/[^/]+\.json$/.exec(id)?.[1];
  return language ? `i18n-${language}` : undefined;
}
