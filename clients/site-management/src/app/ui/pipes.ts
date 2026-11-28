import { Pipe, PipeTransform } from '@angular/core';
import { date, dateTime, money, period, relative } from '../core/format';

@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform { transform(v: number | null | undefined, symbol = true): string { return money(v, symbol); } }

@Pipe({ name: 'trDate' })
export class TrDatePipe implements PipeTransform { transform(v: string | null | undefined): string { return date(v); } }

@Pipe({ name: 'trDateTime' })
export class TrDateTimePipe implements PipeTransform { transform(v: string | null | undefined): string { return dateTime(v); } }

@Pipe({ name: 'ago' })
export class AgoPipe implements PipeTransform { transform(v: string): string { return relative(v); } }

@Pipe({ name: 'period' })
export class PeriodPipe implements PipeTransform { transform(v: string | null | undefined): string { return period(v); } }

export const PIPES = [MoneyPipe, TrDatePipe, TrDateTimePipe, AgoPipe, PeriodPipe] as const;
