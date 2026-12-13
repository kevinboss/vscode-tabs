import assert from 'node:assert/strict';
import { test } from 'node:test';
import { requiredSettings, tabCommands, type RequiredSetting } from './required';

const setting = (name: string): RequiredSetting => {
  const found = requiredSettings.find((candidate) => candidate.name === name);
  assert.ok(found);
  return found;
};

test('the window settings accept only the values the tab strip needs', () => {
  assert.equal(setting('menuBarVisibility').accepts('compact'), true);
  assert.equal(setting('menuBarVisibility').accepts('classic'), false);
  assert.equal(setting('commandCenter').accepts(false), true);
  assert.equal(setting('commandCenter').accepts(undefined), false);
  assert.equal(setting('title').accepts('${activeEditorShort} - ${rootPath}'), true);
  assert.equal(setting('title').accepts('${activeEditorShort}'), false);
});

test('commandsToSkipShell needs both tab commands', () => {
  const skip = setting('commandsToSkipShell');
  assert.equal(skip.accepts([...tabCommands, 'other']), true);
  assert.equal(skip.accepts(['vscodeTabs.nextTab']), false);
  assert.equal(skip.accepts(undefined), false);
});

test('commandsToSkipShell adds only the missing commands to the user list', () => {
  const skip = setting('commandsToSkipShell');
  assert.deepEqual(skip.fix(['other', 'vscodeTabs.nextTab']), ['other', 'vscodeTabs.nextTab', 'vscodeTabs.previousTab']);
  assert.deepEqual(skip.fix(undefined), tabCommands);
});
