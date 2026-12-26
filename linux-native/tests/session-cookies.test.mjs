import test from 'node:test';
import assert from 'node:assert/strict';
import {SessionCookies}from '../src/session-cookies.mjs';
test('official HTTP cookies stay private to one game session and obey domain boundaries',async()=>{
  const first=new SessionCookies(),second=new SessionCookies();
  await first.accept('https://game.aq.com/game/api/login/now',['sid=synthetic; Path=/game/; Secure; HttpOnly','injected=synthetic; Domain=evil.invalid; Path=/']);
  assert.equal(await first.header('https://game.aq.com/game/api/data/gameversion'),'sid=synthetic');
  assert.equal(await second.header('https://game.aq.com/game/api/data/gameversion'),'');
  assert.equal(await first.header('https://evil.invalid/game/'),'');
  assert.equal(await first.header('http://game.aq.com/game/'),'');
  await first.clear();assert.equal(await first.header('https://game.aq.com/game/'),'');
});
