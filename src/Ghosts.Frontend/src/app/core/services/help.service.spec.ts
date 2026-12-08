import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Component } from '@angular/core';
import { HelpService, PageId, pageOf } from './help.service';

@Component({ template: '' })
class Blank {}

describe('pageOf', () => {
  const cases: [string, PageId][] = [
    ['/', 'home'],
    ['/objectives', 'objectives'],
    ['/scenarios', 'scenarios'],
    ['/scenarios/7', 'scenario'],
    ['/executions', 'executions'],
    ['/executions/new?scenarioId=3', 'executionNew'],
    ['/executions/12', 'execution'],
    ['/executions/12/map', 'executionMap'],
    ['/assessment', 'assessment'],
    ['/machines', 'machines'],
    ['/machine-groups', 'machineGroups'],
    ['/timelines', 'timelines'],
    ['/timelines/new', 'timelineEditor'],
    ['/timelines/4/edit', 'timelineEditor'],
    ['/npcs', 'npcs'],
    ['/npcs/abc', 'npc'],
    ['/activities', 'activities'],
    ['/activities/dynamic', 'liveNetwork'],
    ['/social/npc/abc', 'social'],
    ['/n8n-workflows', 'workflows'],
    ['/users', 'users'],
    ['/login', 'login'],
    ['/no-access#x', 'noAccess'],
    ['/nowhere', 'home']
  ];

  for (const [url, page] of cases) {
    it(`reads ${url} as ${page}`, () => expect(pageOf(url)).toBe(page));
  }
});

describe('HelpService', () => {
  let help: HelpService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'machines', component: Blank }, { path: 'timelines/:id/edit', component: Blank }])]
    });
    help = TestBed.inject(HelpService);
  });

  it('starts closed, on the page section', () => {
    expect(help.open()).toBeFalse();
    expect(help.section()).toBe('page');
    expect(help.page()).toBe('home');
  });

  it('opens on a section and clears the last search', () => {
    help.query.set('flag');
    help.show('glossary', 'flag');
    expect(help.open()).toBeTrue();
    expect(help.section()).toBe('glossary');
    expect(help.focus()).toBe('flag');
    expect(help.query()).toBe('');
  });

  it('toggles', () => {
    help.toggle();
    expect(help.open()).toBeTrue();
    help.toggle();
    expect(help.open()).toBeFalse();
  });

  it('follows the router to the page the person is on', async () => {
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/machines');
    expect(help.page()).toBe('machines');
    await router.navigateByUrl('/timelines/3/edit');
    expect(help.page()).toBe('timelineEditor');
  });

  describe('keys', () => {
    const listen = (event: KeyboardEvent) => help.key(event);
    const press = (key: string, target: EventTarget = document.body, init: KeyboardEventInit = {}) => {
      const event = new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init });
      target.dispatchEvent(event);
      return event;
    };

    beforeEach(() => document.addEventListener('keydown', listen));
    afterEach(() => document.removeEventListener('keydown', listen));

    it('opens on ? and closes on Escape', () => {
      expect(press('?').defaultPrevented).toBeTrue();
      expect(help.open()).toBeTrue();
      press('Escape');
      expect(help.open()).toBeFalse();
    });

    it('closes on ? when it is open', () => {
      help.show();
      press('?');
      expect(help.open()).toBeFalse();
    });

    it('leaves ? alone in a text field, and with a modifier key', () => {
      for (const tag of ['input', 'textarea', 'select']) {
        const field = document.body.appendChild(document.createElement(tag));
        expect(press('?', field).defaultPrevented).toBeFalse();
        field.remove();
      }
      press('?', document.body, { ctrlKey: true });
      press('?', document.body, { metaKey: true });
      expect(help.open()).toBeFalse();
    });

    it('leaves Escape alone when it is closed', () => {
      expect(press('Escape').defaultPrevented).toBeFalse();
      expect(help.open()).toBeFalse();
    });
  });

  describe('focus', () => {
    let first: HTMLButtonElement;
    let second: HTMLButtonElement;

    beforeEach(() => {
      first = document.body.appendChild(document.createElement('button'));
      second = document.body.appendChild(document.createElement('button'));
    });

    afterEach(() => {
      first.remove();
      second.remove();
    });

    it('goes back to what had it when the Guide closes', () => {
      first.focus();
      help.show();
      second.focus();
      help.close();
      expect(document.activeElement).toBe(first);
    });

    it('goes back to the opener it was given', () => {
      first.focus();
      help.show('page', null, second);
      help.close();
      expect(document.activeElement).toBe(second);
    });

    it('keeps the first opener when shown again while open', () => {
      first.focus();
      help.show();
      second.focus();
      help.show('how');
      help.close();
      expect(document.activeElement).toBe(first);
    });

    it('does nothing when closed twice', () => {
      first.focus();
      help.show();
      help.close();
      second.focus();
      help.close();
      expect(document.activeElement).toBe(second);
    });
  });
});
