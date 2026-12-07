import { blobBytes, rowsToXlsx } from '../../../shared/spreadsheet';
const blobText = async (b: Blob) => new TextDecoder().decode(await blobBytes(b));
import { TestBed } from '@angular/core/testing';
import { PLATFORM_ID } from '@angular/core';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { AuthService } from '../../../core/auth/auth.service';
import { IdentityService, UserDto } from '../../../core/services/identity.service';
import { ToasterService } from '../../../core/services/toaster.service';
import { BulkUserOperationsComponent } from './bulk-user-operations';

const users: UserDto[] = [
  {
    userId: 'user-1', email: 'ada@example.com', fullName: 'Ada Lovelace', role: 'Editor',
    isActive: true, emailConfirmed: true, roles: ['Editor'], permissions: []
  },
  {
    userId: 'user-2', email: 'alan@example.com', fullName: 'Alan Turing', role: 'Teacher',
    isActive: true, emailConfirmed: true, roles: ['Teacher'], permissions: []
  }
];

describe('BulkUserOperationsComponent', () => {
  const identityService = {
    getRoles: vi.fn(() => of(['Editor', 'Teacher'])),
    getAllUsers: vi.fn(() => of({ items: users, totalCount: users.length, pageNumber: 1, pageSize: 100 })),
    getBulkUserImportTemplate: vi.fn(),
    importUsers: vi.fn(),
    exportUsers: vi.fn(),
    assignBulkRole: vi.fn(() => of({ succeeded: 2, failed: 0, errors: [] }))
  };
  const authService = { hasPermission: vi.fn(() => true) };
  const toaster = {
    confirm: vi.fn(async () => true),
    success: vi.fn(),
    error: vi.fn()
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    await TestBed.configureTestingModule({
      imports: [BulkUserOperationsComponent],
      providers: [
        { provide: IdentityService, useValue: identityService },
        { provide: AuthService, useValue: authService },
        { provide: ToasterService, useValue: toaster },
        { provide: PLATFORM_ID, useValue: 'browser' }
      ]
    }).compileComponents();
  });

  it('loads at most the first 100 users and toggles the visible selection', () => {
    const fixture = TestBed.createComponent(BulkUserOperationsComponent);
    const component = fixture.componentInstance;

    expect(identityService.getAllUsers).toHaveBeenCalledWith(1, 100, '', undefined);
    expect(component.users()).toHaveLength(2);

    component.toggleAll();
    expect(component.selectedUserIds()).toEqual(['user-1', 'user-2']);
    component.toggleAll();
    expect(component.selectedUserIds()).toEqual([]);
  });

  it('accepts only Excel files within the 5 MB limit and hands the service the converted CSV', async () => {
    const component = TestBed.createComponent(BulkUserOperationsComponent).componentInstance;
    const pick = (file: File) => { const input = document.createElement('input'); input.type = 'file'; Object.defineProperty(input, 'files', { value: [file] }); return component.selectFile({ target: input } as unknown as Event); };

    await pick(new File(['data'], 'users.csv', { type: 'text/csv' }));
    expect(component.selectedFile()).toBeNull();
    expect(component.error()).toContain('Excel');

    await pick(new File([new Uint8Array(5 * 1024 * 1024 + 1)], 'users.xlsx'));
    expect(component.selectedFile()).toBeNull();

    await pick(new File([rowsToXlsx([['Email', 'FirstName'], ['a@example.com', 'Ayşe']])], 'users.xlsx'));
    const converted = component.selectedFile()!;
    expect(converted.name.endsWith('.csv')).toBe(true);
    expect(await blobText(converted)).toContain('a@example.com,Ayşe');
  });

  it('keeps the server result after refreshing the visible users following role assignment', async () => {
    const component = TestBed.createComponent(BulkUserOperationsComponent).componentInstance;
    component.selectedUserIds.set(['user-1', 'user-2']);
    component.assignmentRole = 'Editor';
    component.assignmentProduct = 'speed-reading';

    await component.assignRole();

    expect(identityService.assignBulkRole).toHaveBeenCalledWith(['user-1', 'user-2'], 'Editor', false, 'speed-reading');
    expect(toaster.confirm).toHaveBeenCalledWith(expect.stringContaining('Editör, Hızlı Okuma'), expect.anything());
    expect(component.assignmentResult()).toEqual({ succeeded: 2, failed: 0, errors: [] });
    expect(toaster.success).toHaveBeenCalled();
  });

  it('requires a service and never assigns SystemAdmin as a product role', async () => {
    const component = TestBed.createComponent(BulkUserOperationsComponent).componentInstance;
    component.selectedUserIds.set(['user-1']);
    component.assignmentRole = 'Teacher';
    await component.assignRole();
    component.assignmentProduct = 'coaching';
    component.assignmentRole = 'SystemAdmin';
    await component.assignRole();
    expect(identityService.assignBulkRole).not.toHaveBeenCalled();
    expect(toaster.confirm).not.toHaveBeenCalled();
  });
});
