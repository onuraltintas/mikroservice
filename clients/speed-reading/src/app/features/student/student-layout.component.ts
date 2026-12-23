import { Component, ChangeDetectionStrategy } from '@angular/core';
import { StudentShellComponent } from './shell/student-shell.component';

@Component({
  selector: 'app-student-layout',
  standalone: true,
  imports: [StudentShellComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<app-student-shell />`
})
export class StudentLayoutComponent {}
