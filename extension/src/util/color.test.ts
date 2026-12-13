import assert from 'node:assert/strict';
import { test } from 'node:test';
import { opaque, withAlpha } from './color';

test('opaque keeps an opaque colour as it is', () => {
  assert.equal(opaque('#3c3c3c', '#252526'), '#3c3c3c');
});

test('opaque blends a translucent colour over its base', () => {
  assert.equal(opaque('#ffffff80', '#000000'), '#808080');
  assert.equal(opaque('#fff8', '#000'), '#888888');
});

test('opaque gives nothing for a colour that is not hex', () => {
  assert.equal(opaque('red', '#000000'), '');
  assert.equal(opaque('#3c3c3c', 'transparent'), '');
});

test('withAlpha scales the alpha a colour already has', () => {
  assert.equal(withAlpha('#cccccc', 0.2), '#cccccc33');
  assert.equal(withAlpha('#cccccc80', 0.5), '#cccccc40');
  assert.equal(withAlpha('#abc', 1), '#aabbccff');
});

test('withAlpha gives nothing for a colour that is not hex', () => {
  assert.equal(withAlpha('', 0.5), '');
  assert.equal(withAlpha('#ggg', 0.5), '');
});
