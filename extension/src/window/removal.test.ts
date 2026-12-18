import assert from 'node:assert/strict';
import { test } from 'node:test';
import { allCopiesRemoved } from './removal';

const id = 'kevinboss.vscode-tabs';

test('an uninstall marks every copy of the extension as removed', () => {
  const folders = ['kevinboss.vscode-tabs-0.20.0-win32-x64', 'kevinboss.vscode-tabs-0.21.88-win32-x64', 'other.extension-1.0.0'];
  const obsolete = '{"kevinboss.vscode-tabs-0.20.0-win32-x64":true,"kevinboss.vscode-tabs-0.21.88-win32-x64":true}';
  assert.equal(allCopiesRemoved(folders, obsolete, id), true);
});

test('an update leaves the new version live', () => {
  const folders = ['kevinboss.vscode-tabs-0.20.0-win32-x64', 'kevinboss.vscode-tabs-0.22.0-win32-x64'];
  const obsolete = '{"kevinboss.vscode-tabs-0.20.0-win32-x64":true}';
  assert.equal(allCopiesRemoved(folders, obsolete, id), false);
});

test('without any copy or a readable list nothing counts as removed', () => {
  assert.equal(allCopiesRemoved(['other.extension-1.0.0'], '{}', id), false);
  assert.equal(allCopiesRemoved(['kevinboss.vscode-tabs-0.20.0'], 'not json', id), false);
  assert.equal(allCopiesRemoved(['kevinboss.vscode-tabs-0.20.0'], 'null', id), false);
});

test('the publisher and name compare without case', () => {
  assert.equal(allCopiesRemoved(['KevinBoss.vscode-tabs-0.20.0'], '{"KevinBoss.vscode-tabs-0.20.0":true}', 'KevinBoss.Vscode-Tabs'), true);
});
