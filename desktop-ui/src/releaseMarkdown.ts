import MarkdownIt from "markdown-it";

const repositoryPath = "/unknownsecurity/grimoire-exodus";

// Keep navigation within the official release's project. Other links can be
// followed from the original GitHub page, without extending the native bridge.
export function officialReleaseLink(value: string): string | null {
  try {
    const url = new URL(value);
    if (url.protocol !== "https:" || url.username || url.password || url.port) return null;
    const path = url.pathname.toLowerCase();
    if (url.hostname === "github.com" && (path === repositoryPath || path.startsWith(`${repositoryPath}/`))) return url.href;
  } catch { /* Relative links and unsupported schemes use the original release. */ }
  return null;
}

const markdown = new MarkdownIt({ html: false, linkify: true, typographer: true, maxNesting: 32 });
markdown.renderer.rules.link_open = (tokens, index, options, _environment, renderer) => {
  const token = tokens[index]!;
  const url = officialReleaseLink(String(token.attrGet("href") ?? ""));
  token.attrSet("href", url ?? "#");
  token.attrSet("data-release-link", url ?? "source");
  if (!url) token.attrSet("title", "Open the original GitHub release to follow this link");
  return renderer.renderToken(tokens, index, options);
};
// Do not initiate remote image requests from release bodies.
markdown.renderer.rules.image = (tokens, index, options, environment, renderer) => {
  const token = tokens[index]!;
  const alt = renderer.renderInlineAsText(token.children ?? [], options, environment);
  return `<span class="release-image-alt">${markdown.utils.escapeHtml(alt || "Image available on GitHub")}</span>`;
};

export function renderReleaseMarkdown(source: string): string {
  return markdown.render(source || "No description was published for this release.");
}
