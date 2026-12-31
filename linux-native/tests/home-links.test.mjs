import test from 'node:test';
import assert from 'node:assert/strict';
import {homeLink} from '../src/home-links.mjs';

test('Home opens its exact Reddit contact profile and existing public sites', () => {
  for (const value of ['https://www.reddit.com/user/Helpful_Cow466/',
    'https://github.com/UnknownSecurity/grimoire-exodus/issues/new', 'https://www.artix.com/calendar/'])
    assert.equal(homeLink(value), value);
});
test('Home contact navigation rejects other profiles, lookalikes, credentials and schemes', () => {
  for (const value of ['https://www.reddit.com/user/Other/', 'https://www.reddit.com/user/Helpful_Cow466/?redirect=elsewhere',
    'https://www.reddit.com.evil.test/user/Helpful_Cow466/', 'https://user:password@github.com/',
    'http://www.reddit.com/user/Helpful_Cow466/', 'javascript:alert(1)', 'file:///tmp/example', 'not a URL'])
    assert.throws(() => homeLink(value));
});
