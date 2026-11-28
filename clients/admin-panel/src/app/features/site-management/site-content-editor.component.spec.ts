import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ToasterService } from '../../core/services/toaster.service';
import { ContentFieldComponent, blank } from './content-field.component';
import { SiteContentEditorComponent } from './site-content-editor.component';
import { SiteManagementAdminService } from './site-management-admin.service';

const FOOTER = { key: 'footer', group: 'Genel', label: 'Alt bilgi', isCustomized: false, content: { text: 'Eski' }, defaultContent: { text: 'Eski' } };
const PRICING = {
  key: 'pricing', group: 'Fiyatlar', label: 'Fiyat sayfası', isCustomized: false,
  content: { tiers: [{ name: 'A', icon: 'building', color: 'm-finance', popular: true }] },
  defaultContent: { tiers: [{ name: 'A', icon: 'building', color: 'm-finance', popular: true }] }
};

// 28.11.2026: the texts of onalsitetakip.com are edited here.
describe('Site Takip admin: site content', () => {
  function setup(save = vi.fn((key: string, content: unknown) => of({ ...FOOTER, isCustomized: true, content }))) {
    const toaster = { success: vi.fn(), error: vi.fn() };
    const service = {
      getContent: vi.fn(() => of([FOOTER, PRICING])),
      saveContent: save,
      resetContent: vi.fn(() => of(FOOTER))
    };
    TestBed.configureTestingModule({
      providers: [{ provide: SiteManagementAdminService, useValue: service }, { provide: ToasterService, useValue: toaster }]
    });
    const component = TestBed.runInInjectionContext(() => new SiteContentEditorComponent());
    component.ngOnInit();
    return { component, toaster, service };
  }

  it('groups the sections and edits a copy, not the loaded section', () => {
    const { component } = setup();
    expect(component.groups().map(g => g.name)).toEqual(['Genel', 'Fiyatlar']);
    (component.holder['root'] as { text: string }).text = 'Yeni';
    expect(FOOTER.content.text).toBe('Eski');
  });

  it('saves the draft and marks the section edited', () => {
    const { component, toaster, service } = setup();
    (component.holder['root'] as { text: string }).text = 'Yeni';
    component.save();
    expect(service.saveContent).toHaveBeenCalledWith('footer', { text: 'Yeni' });
    expect(component.sections()[0].isCustomized).toBe(true);
    expect(toaster.success).toHaveBeenCalled();
  });

  it('shows why a save was refused', () => {
    const { component, toaster } = setup(vi.fn(() => throwError(() => ({ error: { message: 'Bilinmeyen alan: x.' } }))));
    component.save();
    expect(toaster.error).toHaveBeenCalledWith('Bilinmeyen alan: x.');
  });

  it('adds an empty item of the same shape and moves items', () => {
    const holder: Record<string, unknown> = { tiers: [{ name: 'A' }, { name: 'B' }] };
    const field = TestBed.runInInjectionContext(() => new ContentFieldComponent());
    TestBed.runInInjectionContext(() => {
      (field as unknown as { holder: () => unknown }).holder = () => holder;
      (field as unknown as { name: () => unknown }).name = () => 'tiers';
      (field as unknown as { template: () => unknown }).template = () => PRICING.defaultContent.tiers;
    });
    field.move(0, 1);
    expect((holder['tiers'] as { name: string }[]).map(t => t.name)).toEqual(['B', 'A']);
    field.add();
    expect((holder['tiers'] as unknown[])[2]).toEqual({ name: '', icon: 'building', color: 'm-finance', popular: false });
    field.remove(0);
    expect((holder['tiers'] as unknown[]).length).toBe(2);
    expect(blank(['x'])).toEqual([]);
  });
});
