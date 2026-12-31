// Keep contact navigation limited to the existing public sites and the exact
// maintainer profile used by Home. Do not grant access to arbitrary Reddit links.
export function homeLink(address) {
  let url;
  try { url = new URL(address); } catch { throw new Error('Invalid link.'); }
  const profile = url.href === 'https://www.reddit.com/user/Helpful_Cow466/';
  if (url.protocol !== 'https:' || url.username || url.password
    || (!profile && !['github.com', 'www.aq.com', 'www.artix.com'].includes(url.hostname)))
    throw new Error('Untrusted link.');
  return url.href;
}
