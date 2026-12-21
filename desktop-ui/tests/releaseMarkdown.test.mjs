import test from 'node:test';
import assert from 'node:assert/strict';
import { officialReleaseLink, renderReleaseMarkdown } from '../src/releaseMarkdown.ts';

test('release descriptions render headings, emphasis, lists, tables and escaped code', () => {
  const html = renderReleaseMarkdown('# Release\n\n## Highlights\n\n- **Plugin Studio** and `SDK 1.0`\n- *Calendar*\n\n> Preview build\n\n| Feature | Status |\n| --- | --- |\n| Editor | Ready |\n\n```csharp\nif (a < b) Run();\n```');
  for (const expected of ['<h1>Release</h1>', '<h2>Highlights</h2>', '<ul>', '<strong>Plugin Studio</strong>', '<code>SDK 1.0</code>', '<em>Calendar</em>', '<blockquote>', '<table>', 'a &lt; b']) assert.ok(html.includes(expected), expected);
});
test('raw HTML, script URLs and remote images cannot become active release content', () => {
  const html = renderReleaseMarkdown('<script>alert(1)</script>\n\n<img src=x onerror="alert(1)">\n\n[bad](javascript:alert(1))\n\n![<img onerror=alert(1)>](https://example.com/tracker.png)');
  assert.ok(!/<script|<img|<iframe|href="javascript:/i.test(html));
  assert.ok(html.includes('&lt;script&gt;'));
  assert.ok(html.includes('release-image-alt'));
});
test('official changelog links work; offsite and relative links fall back to GitHub', () => {
  const url = 'https://github.com/UnknownSecurity/grimoire-exodus/compare/v1.8.0...v1.9.0';
  assert.equal(officialReleaseLink(url), url);
  for (const unsafe of ['javascript:alert(1)', 'file:///example', 'https://github.com.evil.example/UnknownSecurity/grimoire-exodus/', 'https://github.com/UnknownSecurity/grimoire-exodus-evil/', 'https://user@github.com/UnknownSecurity/grimoire-exodus/', 'https://github.com:8443/UnknownSecurity/grimoire-exodus/', '../README.md']) assert.equal(officialReleaseLink(unsafe), null);
  assert.ok(renderReleaseMarkdown(`[Changelog](${url})`).includes(`data-release-link="${url}"`));
  assert.ok(renderReleaseMarkdown('[Website](https://example.com/)').includes('data-release-link="source"'));
});
