import assert from 'node:assert/strict';
import { test } from 'node:test';
import { parseJsonc } from './jsonc';

test('parseJsonc drops line and block comments', () => {
  assert.deepEqual(parseJsonc('{\n  // name\n  "a": 1, /* the b */ "b": 2\n}'), { a: 1, b: 2 });
});

test('parseJsonc drops trailing commas in objects and arrays', () => {
  assert.deepEqual(parseJsonc('{ "a": [1, 2,], "b": { "c": 3, }, }'), { a: [1, 2], b: { c: 3 } });
});

test('parseJsonc keeps comment markers and escaped quotes inside strings', () => {
  assert.deepEqual(parseJsonc('{ "url": "https://x/*y*/", "q": "say \\"hi\\" // ok" }'), {
    url: 'https://x/*y*/',
    q: 'say "hi" // ok',
  });
});

test('parseJsonc skips a byte order mark', () => {
  assert.deepEqual(parseJsonc('﻿{ "a": 1 }'), { a: 1 });
});
