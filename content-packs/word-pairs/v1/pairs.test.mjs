import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';

// Decision 26.12.2026: the different pairs of Kelime Çiftleri are real words; each level uses one kind of difference.
const pools = JSON.parse(fs.readFileSync(new URL('./pairs.json', import.meta.url), 'utf8'));
const levels = ['1', '2', '3', '4', '5'];
const lookAlikes = new Set(['ıi', 'oö', 'uü', 'cç', 'sş', 'gğ']);
const isLookAlike = (a, b) => lookAlikes.has(a + b) || lookAlikes.has(b + a);
const changedAt = (a, b) => a.length === b.length ? [...a].flatMap((letter, index) => letter === b[index] ? [] : [index]) : null;
const isSubstitution = (a, b) => changedAt(a, b)?.length === 1;
const isNeighbourSwap = (a, b) => {
  const at = changedAt(a, b);
  return at?.length === 2 && at[1] === at[0] + 1 && a[at[0]] === b[at[1]] && a[at[1]] === b[at[0]];
};
const rules = {
  1: (a, b) => isSubstitution(a, b) && changedAt(a, b)[0] === 0,
  2: (a, b) => isSubstitution(a, b) && changedAt(a, b)[0] > 0 && !isLookAlike(a[changedAt(a, b)[0]], b[changedAt(a, b)[0]]),
  3: (a, b) => isSubstitution(a, b) && isLookAlike(a[changedAt(a, b)[0]], b[changedAt(a, b)[0]]),
  4: isNeighbourSwap,
  5: (a, b) => a.length >= 7 && b.length >= 7 && (isSubstitution(a, b) || isNeighbourSwap(a, b))
};
const averageLength = pairs => pairs.flat().join('').length / pairs.flat().length;

test('two bands with five levels', () => {
  assert.deepEqual(Object.keys(pools), ['young', 'adult']);
  for (const band of Object.values(pools)) assert.deepEqual(Object.keys(band), levels);
});

for (const band of ['young', 'adult']) for (const level of levels) {
  test(`${band} level ${level}: 24 pairs, 48 distinct words, one kind of difference`, () => {
    const pairs = pools[band][level], words = pairs.flat();
    assert.equal(pairs.length, 24);
    assert.deepEqual(words.filter((word, index) => words.indexOf(word) !== index), []);
    assert.deepEqual(words.filter(word => !/^[abcçdefgğhıijklmnoöprsştuüvyz]{3,12}$/.test(word)), []);
    assert.deepEqual(pairs.filter(pair => pair.length !== 2 || !rules[level](...pair)), []);
  });
}

test('the adult band never has shorter words than the young band', () => {
  for (const level of levels)
    assert.ok(averageLength(pools.adult[level]) >= averageLength(pools.young[level]), `level ${level}`);
});
