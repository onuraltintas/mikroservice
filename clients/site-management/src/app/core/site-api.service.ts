import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface PublicCmsSection {
  sectionKey: string;
  title: string;
  subtitle?: string | null;
  payloadJson: string;
  displayOrder: number;
}

export interface SetupBlockInput {
  name: string;
  floorCount: number;
  unitsPerFloor: number;
  unitPrefix?: string | null;
}

export interface PropertySetupRequest {
  name: string;
  propertyType: number;
  city?: string | null;
  district?: string | null;
  address?: string | null;
  monthlyLateFeePercent: number;
  openingAccountName: string;
  openingAccountType: number;
  bankName?: string | null;
  iban?: string | null;
  openingBalanceMinorUnits: number;
  blocks: SetupBlockInput[];
}

export interface UnitOccupancyDto {
  id: string;
  role: number;
  fullName: string;
  phoneNumber?: string | null;
  email?: string | null;
  startDate: string;
  endDate?: string | null;
  isActive: boolean;
}

export interface UnitDto {
  id: string;
  blockId: string;
  blockName: string;
  unitNumber: string;
  floorNumber: number;
  unitType: number;
  areaSquareMeters: number;
  landShareRatio: number;
  isActive: boolean;
  activeOccupancies: UnitOccupancyDto[];
}

export interface BlockDto {
  id: string;
  name: string;
  floorCount: number;
  isDefault: boolean;
  units: UnitDto[];
}

export interface PropertyStructureDto {
  propertyId: string;
  propertyName: string;
  propertyType: number;
  monthlyLateFeePercent: number;
  unitCapacityLimit: number;
  blocks: BlockDto[];
}

@Injectable({ providedIn: 'root' })
export class SiteApiService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/site-management/v1';

  getPublicCms(): Observable<{ sections: PublicCmsSection[] }> {
    return this.http.get<{ sections: PublicCmsSection[] }>(`${this.base}/cms/public`);
  }

  submitInquiry(payload: {
    fullName: string;
    email: string;
    phoneNumber?: string;
    propertyName?: string;
    estimatedUnitCount?: number | null;
    message: string;
  }): Observable<unknown> {
    return this.http.post(`${this.base}/cms/inquiries`, payload);
  }

  setupProperty(payload: PropertySetupRequest): Observable<PropertyStructureDto> {
    return this.http.post<PropertyStructureDto>(`${this.base}/properties/setup`, payload);
  }

  getPropertyStructure(propertyId: string): Observable<PropertyStructureDto> {
    return this.http.get<PropertyStructureDto>(`${this.base}/properties/${propertyId}/structure`);
  }

  transferOccupancy(
    propertyId: string,
    unitId: string,
    payload: {
      role: number;
      newFullName: string;
      phoneNumber?: string;
      email?: string;
      effectiveDate: string;
      closePreviousActiveOfSameRole: boolean;
    }
  ): Observable<UnitOccupancyDto> {
    return this.http.post<UnitOccupancyDto>(`${this.base}/properties/${propertyId}/units/${unitId}/transfer`, payload);
  }

  bulkImportCsv(propertyId: string, csvContent: string): Observable<{
    createdBlocks: number;
    createdUnits: number;
    createdOccupancies: number;
    skippedDuplicates: number;
    warnings: string[];
  }> {
    return this.http.post<{
      createdBlocks: number;
      createdUnits: number;
      createdOccupancies: number;
      skippedDuplicates: number;
      warnings: string[];
    }>(`${this.base}/properties/${propertyId}/units/bulk-import-csv`, { csvContent });
  }
}
