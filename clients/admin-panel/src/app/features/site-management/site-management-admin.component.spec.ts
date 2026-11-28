import { TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ToasterService } from '../../core/services/toaster.service';
import { SiteManagementAdminComponent } from './site-management-admin.component';
import { SiteManagementAdminService } from './site-management-admin.service';

// 28.11.2026: saving the company details said nothing the admin could see (a card at the top, out of sight below the form).
describe('Site Takip admin: company details', () => {
  function setup(save: () => Observable<unknown>) {
    const toaster = { success: vi.fn(), error: vi.fn() };
    const service = { saveCompany: vi.fn(save) };
    TestBed.configureTestingModule({
      providers: [{ provide: SiteManagementAdminService, useValue: service }, { provide: ToasterService, useValue: toaster }]
    });
    const component = TestBed.runInInjectionContext(() => new SiteManagementAdminComponent());
    component.company.set({ phone: '0212 000 00 00' } as never);
    return { component, toaster, service };
  }

  it('tells with a toast that the details were saved', () => {
    const { component, toaster } = setup(() => of({ phone: '0212 111 11 11' } as never));
    component.saveCompany();
    expect(toaster.success).toHaveBeenCalledWith('Şirket bilgileri kaydedildi.');
    expect(component.savingCompany()).toBe(false);
  });

  it('shows the server message as an error toast', () => {
    const { component, toaster } = setup(() => throwError(() => ({ error: { message: 'Telefon geçersiz.' } })));
    component.saveCompany();
    expect(toaster.error).toHaveBeenCalledWith('Telefon geçersiz.');
  });

  it('does not send a second save while one is running', () => {
    const pending = new Subject<never>();
    const { component, service } = setup(() => pending);
    component.saveCompany();
    component.saveCompany();
    expect(service.saveCompany).toHaveBeenCalledOnce();
    expect(component.savingCompany()).toBe(true);
  });
});

describe('Site Takip admin: plan and CMS forms', () => {
  function setup() {
    const toaster = { success: vi.fn(), error: vi.fn() };
    const service = {
      updatePropertyPlan: vi.fn(() => new Subject<never>()),
      getProperties: vi.fn(() => of([]))
    };
    TestBed.configureTestingModule({
      providers: [{ provide: SiteManagementAdminService, useValue: service }, { provide: ToasterService, useValue: toaster }]
    });
    const component = TestBed.runInInjectionContext(() => new SiteManagementAdminComponent());
    component.selectProperty({ id: 'p1', name: 'Gül Apt', status: 3, unitCapacityLimit: 10, monthlyLateFeePercent: 5, smsMonthlyLimit: 0 } as never);
    return { component, toaster, service };
  }

  it('names an archived site as archived', () => {
    const { component } = setup();
    expect(component.statusLabel(3)).toBe('Arşivlenmiş');
    expect(component.statusLabel(2)).toBe('Askıda');
  });

  it('stops an empty unit limit or a late fee over 10 % before sending', () => {
    const { component, toaster, service } = setup();
    component.editUnitLimit = null as never;
    component.savePropertyPlan();
    component.editUnitLimit = 10;
    component.editLateFee = 20;
    component.savePropertyPlan();
    expect(service.updatePropertyPlan).not.toHaveBeenCalled();
    expect(toaster.error).toHaveBeenCalledWith('Daire kapasite limiti en az 1 olmalıdır.');
    expect(toaster.error).toHaveBeenCalledWith('Aylık gecikme oranı %0 ile %10 arasında olmalıdır.');
  });

  it('sends the plan once while saving', () => {
    const { component, service } = setup();
    component.savePropertyPlan();
    component.savePropertyPlan();
    expect(service.updatePropertyPlan).toHaveBeenCalledOnce();
    expect(component.savingPlan()).toBe(true);
  });

});

describe('Site Takip admin: contact messages', () => {
  function setup(reply: () => Observable<unknown>) {
    const toaster = { success: vi.fn(), error: vi.fn() };
    const service = { replyToInquiry: vi.fn(reply), getInquiries: vi.fn(() => of([])) };
    TestBed.configureTestingModule({
      providers: [{ provide: SiteManagementAdminService, useValue: service }, { provide: ToasterService, useValue: toaster }]
    });
    const component = TestBed.runInInjectionContext(() => new SiteManagementAdminComponent());
    const inquiry = { id: 'i1', fullName: 'Ali', email: 'ali@example.com', message: 'Demo', isReviewed: false, createdAtUtc: '2026-11-28T10:00:00Z', replies: [] };
    component.inquiries.set([inquiry as never, { ...inquiry, id: 'i2', isReviewed: true } as never]);
    return { component, toaster, service, inquiry };
  }

  it('counts and lists the messages waiting for an answer', () => {
    const { component } = setup(() => of({}));
    expect(component.pendingCount()).toBe(1);
    expect(component.visibleInquiries().map(i => i.id)).toEqual(['i1']);
    component.inquiryFilter.set('all');
    expect(component.visibleInquiries().length).toBe(2);
  });

  it('sends the answer once, adds it to the message and says so', () => {
    const reply = { id: 'r1', subject: 'Yanıt', body: 'Salı uygun.', sentAtUtc: '2026-11-28T11:00:00Z' };
    const { component, toaster, service, inquiry } = setup(() => of(reply));
    component.toggleInquiry('i1');
    component.replyBody = '  Salı uygun.  ';
    component.sendReply(inquiry as never);
    expect(service.replyToInquiry).toHaveBeenCalledWith('i1', { subject: null, body: 'Salı uygun.' });
    expect(component.inquiries()[0].replies).toEqual([reply]);
    expect(component.inquiries()[0].isReviewed).toBe(true);
    expect(component.statusOf(component.inquiries()[0])).toBe('Yanıtlandı (1)');
    expect(toaster.success).toHaveBeenCalledWith('Yanıt ali@example.com adresine gönderildi.');
    expect(component.openInquiry()).toBeNull();
  });

  it('shows the server message when the answer cannot be sent', () => {
    const { component, toaster, inquiry } = setup(() => throwError(() => ({ error: { message: 'Yanıt en çok 5000 karakter olabilir.' } })));
    component.replyBody = 'Merhaba';
    component.sendReply(inquiry as never);
    expect(toaster.error).toHaveBeenCalledWith('Yanıt en çok 5000 karakter olabilir.');
  });
});
