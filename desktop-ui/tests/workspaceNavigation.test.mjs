import test from 'node:test';
import assert from 'node:assert/strict';
import { resolveWorkspaceRoute } from '../src/workspaceNavigation.ts';

test('background state publication preserves full-page workspaces while native game is hidden', () => {
  for (const drawer of ['bot-manager-v2', 'plugin-manager'])
    for (const route of ['bots', 'legionnaire', 'home', 'plugins', 'settings'])
      assert.equal(resolveWorkspaceRoute({ workspace: drawer, homeVisible: true }, route), route);
  for (const workspace of ['plugins', 'settings', 'repository', 'accounts', 'legionnaire']) {
    assert.equal(resolveWorkspaceRoute({ workspace, homeVisible: true }, workspace), workspace);
    assert.equal(resolveWorkspaceRoute({ workspace, homeVisible: true }, 'home'), workspace);
  }
});
test('native Home and client navigation leave a workbench deliberately', () => {
  assert.equal(resolveWorkspaceRoute({ workspace: null, homeVisible: true }, 'plugins'), 'home');
  assert.equal(resolveWorkspaceRoute({ workspace: null, homeVisible: false }, 'settings'), 'bots');
  assert.equal(resolveWorkspaceRoute({ workspace: null, homeVisible: true }, 'repository'), 'home');
  assert.equal(resolveWorkspaceRoute({ workspace: null, homeVisible: false }, 'repository'), 'bots');
  assert.equal(resolveWorkspaceRoute({ workspace: null, homeVisible: false }, 'tools'), 'tools');
});

test('Account and Legionnaire workspaces remain distinct across background publications', () => {
  assert.equal(resolveWorkspaceRoute({ workspace: 'legionnaire', homeVisible: true }, 'accounts'), 'legionnaire');
  assert.equal(resolveWorkspaceRoute({ workspace: 'accounts', homeVisible: true }, 'legionnaire'), 'accounts');
  assert.equal(resolveWorkspaceRoute({ workspace: null, homeVisible: false }, 'accounts'), 'bots');
});
