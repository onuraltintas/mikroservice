import fs from 'node:fs';
import { revisePattern } from './rules.mjs';

const source = JSON.parse(fs.readFileSync(new URL('../v6/programs.json', import.meta.url), 'utf8'));
const programs = source.map(({ previousPattern: _, previousDescription: __, pattern, ...rest }) =>
  ({ ...rest, previousPattern: pattern, pattern: revisePattern(pattern) }));
fs.writeFileSync(new URL('./programs.json', import.meta.url), JSON.stringify(programs, null, 2) + '\n');
