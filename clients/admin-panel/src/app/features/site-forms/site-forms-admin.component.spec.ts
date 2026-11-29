import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { vi } from 'vitest';
import {
  ContactDetailsAdmin, ContactDetailsRow, ContactDetailsShown, FormMessage, SiteFormsAdminService
} from '../../core/services/site-forms-admin.service';
import { ToasterService } from '../../core/services/toaster.service';
import { SiteFormsAdminComponent } from './site-forms-admin.component';

/** İletişim ve bülten (28.11.2026): one screen for the four sites' messages, addresses and newsletters. */
describe('SiteFormsAdminComponent', () => {
  const message: FormMessage = {
    id: 'm1', name: 'TEST Kişi', organization: null, email: 'test@example.com', phone: null, message: 'TEST sorusu',
    createdAt: '2026-11-28T10:00:00Z', answeredAt: null, reply: null, repliedAt: null
  };

  function setup(params: Record<string, string>) {
    localStorage.removeItem('site-forms-admin-site');
    const api = {
      messages: vi.fn(() => of({ total: 1, items: [message] })),
      reply: vi.fn(() => of({ ...message, answeredAt: '2026-11-28T11:00:00Z', reply: 'Merhaba', repliedAt: '2026-11-28T11:00:00Z' })),
      subscribers: vi.fn(() => of({ total: 7, items: [] })),
      campaigns: vi.fn(() => of([{ id: 'c1', site: 'maxkoc', subject: 'Kasım', body: 'metin', status: 'Draft', createdAt: '', updatedAt: '', sentAt: null, recipientCount: 0, queuedCount: 0, delivery: null }])),
      sendCampaign: vi.fn(() => of({}))
    };
    const toaster = { success: vi.fn(), error: vi.fn(), warning: vi.fn(), info: vi.fn() };
    TestBed.configureTestingModule({
      imports: [SiteFormsAdminComponent],
      providers: [
        provideRouter([]),
        { provide: SiteFormsAdminService, useValue: api },
        { provide: ToasterService, useValue: toaster },
        { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap(params)), snapshot: { queryParamMap: convertToParamMap({}) } } }
      ]
    });
    const fixture = TestBed.createComponent(SiteFormsAdminComponent);
    fixture.detectChanges();
    return { fixture, api, toaster };
  }

  it('opens the site in the address (the team notice links there) and answers by e-mail', async () => {
    const { fixture, api, toaster } = setup({ site: 'maxkoc', tab: 'messages' });
    expect(api.messages).toHaveBeenCalledWith('maxkoc', 'open', '', 0, 50);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('maxkoc.com iletişim formundan');

    const component = fixture.componentInstance;
    component.openReply(message);
    component.replyText = 'Merhaba';
    await component.sendReply(message);
    expect(api.reply).toHaveBeenCalledWith('maxkoc', 'm1', 'Merhaba');
    expect(toaster.success).toHaveBeenCalled();
    expect(component.messages()[0].reply).toBe('Merhaba');
  });

  it('switches sites with the picker', () => {
    const { fixture, api } = setup({ tab: 'messages' });
    expect(api.messages).toHaveBeenLastCalledWith('eduivme', 'open', '', 0, 50);
    fixture.componentInstance.chooseSite('masterhizliokuma');
    expect(api.messages).toHaveBeenLastCalledWith('masterhizliokuma', 'open', '', 0, 50);
  });

  it('asks before sending a newsletter and says how many readers it reaches', async () => {
    const { fixture, api } = setup({ site: 'maxkoc', tab: 'campaigns' });
    await fixture.whenStable();
    const campaign = fixture.componentInstance.campaigns()[0];
    await fixture.componentInstance.send(campaign);
    expect(api.sendCampaign).not.toHaveBeenCalled();
    expect(fixture.componentInstance.sendCheck()).toEqual({ id: 'c1', count: 7 });
    await fixture.componentInstance.send(campaign);
    expect(api.sendCampaign).toHaveBeenCalledWith('maxkoc', 'c1');
  });

  it('edits the shared contact details and shows where each site\'s value comes from', async () => {
    const row = (key: string, values: Partial<ContactDetailsRow> = {}): ContactDetailsRow => ({
      key: key as ContactDetailsRow['key'], email: null, phone: null, address: null, workingHours: null, mapUrl: null,
      hideEmail: false, hidePhone: false, hideAddress: false, hideWorkingHours: false, hideMapUrl: false, updatedAt: null, ...values
    });
    const shown = (values: Partial<ContactDetailsShown>): ContactDetailsShown => ({ email: null, phone: null, address: null, workingHours: null, mapUrl: null, ...values });
    const admin: ContactDetailsAdmin = {
      shared: row('shared', { email: 'bilgi@example.com', phone: '+90 212 000 00 00' }),
      sites: [
        { site: 'eduivme', own: row('eduivme'), shown: shown({ email: 'bilgi@example.com', phone: '+90 212 000 00 00' }) },
        { site: 'maxkampus', own: row('maxkampus'), shown: shown({ email: 'bilgi@example.com', phone: '+90 212 000 00 00' }) },
        { site: 'maxkoc', own: row('maxkoc', { phone: '0850 000 00 00', hideEmail: true }), shown: shown({ phone: '0850 000 00 00' }) },
        { site: 'masterhizliokuma', own: row('masterhizliokuma'), shown: shown({ email: 'bilgi@example.com', phone: '+90 212 000 00 00' }) }
      ]
    };
    const { fixture, api, toaster } = setup({ tab: 'details' });
    Object.assign(api, { contactDetails: vi.fn(() => of(admin)), saveContactDetails: vi.fn(() => of(admin)) });
    const component = fixture.componentInstance;
    await component.load();
    fixture.detectChanges();

    expect(component.title()).toBe('İletişim bilgileri');
    expect(component.draft.email).toBe('bilgi@example.com');
    expect(component.source('maxkoc', 'phone')).toBe('own');
    expect(component.source('maxkoc', 'email')).toBe('hidden');
    expect(component.source('eduivme', 'phone')).toBe('shared');
    expect(component.source('eduivme', 'address')).toBe('empty');
    expect(fixture.nativeElement.textContent).toContain('Sitelerde görünen');

    component.chooseDetails('maxkoc');
    expect(component.draft.phone).toBe('0850 000 00 00');
    expect(component.draft.hideEmail).toBe(true);
    component.draft.address = '  ';
    await component.saveDetails();
    expect((api as unknown as { saveContactDetails: ReturnType<typeof vi.fn> }).saveContactDetails)
      .toHaveBeenCalledWith('maxkoc', expect.objectContaining({ phone: '0850 000 00 00', address: null, hideEmail: true }));
    expect(toaster.success).toHaveBeenCalled();
  });
});
