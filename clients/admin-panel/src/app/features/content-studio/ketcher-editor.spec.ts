import { commonJs } from './ketcher-editor';

describe('Ketcher loading', () => {
  it('takes a CommonJS module\'s exports from under default and leaves ES modules as they are', () => {
    const createRoot = () => undefined;
    expect(commonJs({ default: { createRoot } }) as unknown).toEqual({ createRoot });
    expect(commonJs({ __esModule: true, default: { createRoot } } as object) as unknown).toEqual({ createRoot });
    const esModule = { Editor: {}, default: { other: true } };
    expect(commonJs(esModule)).toBe(esModule);
    const plain = { createRoot };
    expect(commonJs(plain)).toBe(plain);
  });
});
