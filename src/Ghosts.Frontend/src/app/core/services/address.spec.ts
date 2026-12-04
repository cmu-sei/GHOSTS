import { appAddress, currentAppPath, parentAddress, resolveAddress, webSocketAddress } from './address';

describe('addresses', () => {
  for (const [base, prefix] of [['https://range.example.org/', ''], ['https://range.example.org/ghosts/', '/ghosts']]) {
    describe(`with a base of ${prefix || '/'}`, () => {
      it('resolves API paths under the base', () => {
        expect(resolveAddress('api/me', base)).toBe(`https://range.example.org${prefix}/api/me`);
        expect(resolveAddress('assets/config.json', base)).toBe(`https://range.example.org${prefix}/assets/config.json`);
      });

      it('keeps an absolute address', () => {
        expect(resolveAddress('http://localhost:5000/api', base)).toBe('http://localhost:5000/api');
      });

      it('makes WebSocket addresses', () => {
        expect(webSocketAddress('api/hubs/execution?executionId=1', base))
          .toBe(`wss://range.example.org${prefix}/api/hubs/execution?executionId=1`);
        expect(webSocketAddress('api/clientHub', base.replace('https', 'http'))).toBe(`ws://range.example.org${prefix}/api/clientHub`);
      });

      it('puts app paths under the base and reads them back', () => {
        expect(appAddress('/scenarios/3', base)).toBe(`https://range.example.org${prefix}/scenarios/3`);
        expect(currentAppPath(`https://range.example.org${prefix}/scenarios/3?tab=a`, base)).toBe('/scenarios/3?tab=a');
        expect(currentAppPath(`https://range.example.org${prefix}/`, base)).toBe('/');
      });

      it('finds the API root from its api address', () => {
        expect(parentAddress(`https://range.example.org${prefix}/api`)).toBe(`https://range.example.org${prefix}/`);
        expect(parentAddress(`https://range.example.org${prefix}/api/`)).toBe(`https://range.example.org${prefix}/`);
      });
    });
  }
});
