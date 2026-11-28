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
