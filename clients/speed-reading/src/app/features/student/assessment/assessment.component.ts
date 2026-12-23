import { Component, OnInit, OnDestroy, inject, signal, computed, effect, untracked, ChangeDetectionStrategy } from '@angular/core';
import { exerciseTitleLabel, exerciseTypeLabel } from '../../../shared/utils/exercise-type-label';
import { difficultyLabel } from '../../../shared/utils/difficulty-label';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { AssessmentService } from '../../../services/assessment.service';
import { ToasterService } from '../../../core/services/toaster.service';
import { AuthService } from '../../../core/services/auth.service';
import { switchMap } from 'rxjs';

interface AssessmentExercise {
  id: string;
  name: string;
  description: string;
  completed: boolean;
  icon: string;
  typeName: string;
  difficultyLevel: number;
}

@Component({
  selector: 'app-assessment',
  standalone: true,
  imports: [
    CommonModule,
    RouterModule,
    FormsModule
  ],
  templateUrl: './assessment.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './assessment.component.scss'
})
export class AssessmentComponent implements OnInit, OnDestroy {
  private assessmentService = inject(AssessmentService);
  private authService = inject(AuthService);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  private toaster = inject(ToasterService);

  // State
  loading = signal(true);
  calculating = signal(false);
  exercises = signal<AssessmentExercise[]>([]);
  exerciseIds = signal<{ readingSpeed: string; comprehension: string; focus: string } | null>(null);
  currentStep = signal(0);
  showResult = signal(false);
  result = signal<any>(null);
  assessmentAttemptId = signal<string | null>(null);
  assessmentPhase = signal(1);
  programProgressId = signal<string | null>(null);

  // Comprehension Exercise State


  constructor() {
    // Listen to assessment service refresh trigger (when exercises are completed)
    // Use effect to reactively watch ONLY the trigger signal
    let lastProcessedTrigger = 0;
    effect(() => {
      const trigger = this.assessmentService.getRefreshTrigger()();

      // Use untracked to read other signals without creating dependencies
      untracked(() => {
        // Only process if trigger increased
        if (trigger > 0 && trigger > lastProcessedTrigger) {
          lastProcessedTrigger = trigger;
          this.loadAssessmentExercises();
        }
      });
    });
  }

  ngOnInit(): void {
    this.assessmentPhase.set(this.getRequestedPhase());
    this.programProgressId.set(this.route.snapshot.queryParamMap.get('programProgressId'));
    this.loadAssessmentExercises();
  }

  ngOnDestroy(): void {
    // Cleanup if needed
  }

  loadAssessmentExercises(): void {
    this.loading.set(true);

    this.assessmentService.startAttempt({
      phase: this.assessmentPhase(),
      formVersion: this.formVersionForPhase(),
      language: 'tr-TR',
      ageGroupConfigurationId: this.authService.currentUserValue?.ageGroupId ?? undefined,
      expectedExerciseCount: 3,
      programProgressId: this.programProgressId() ?? undefined
    }).pipe(
      switchMap(attempt => {
        this.assessmentAttemptId.set(attempt.id);
        return this.assessmentService.getAssessmentExercises(attempt.id);
      })
    ).subscribe({
      next: (data: any) => {
        if (data) {
          // Store exercise IDs
          this.exerciseIds.set({
            readingSpeed: data.comprehensionExerciseId,
            comprehension: data.visualExpansionExerciseId,
            focus: data.focusExerciseId
          });

          // Dynamic exercise loading
          if (data.exercises && data.exercises.length > 0) {
            this.exercises.set(data.exercises.map((ex: any) => ({
              id: ex.id,
              name: ex.name,
              description: ex.description,
              completed: ex.isCompleted,
              typeName: ex.typeName,
              difficultyLevel: ex.difficultyLevel || 2,
              icon: this.getIconForType(ex.typeName)
            })));
          } else {
            console.warn('No exercises list returned from backend.');
            this.exercises.set([]);
          }
        } else {
          this.toaster.error('Değerlendirme egzersizleri yüklenemedi');
        }

        this.loading.set(false);
      },
      error: (error) => {
        if (error.error?.code === 'Assessment.BaselineDuringTraining') {
          // A program may have been assigned after the route's availability check.
          this.loading.set(false);
          this.router.navigate(['/student/dashboard']);
          return;
        }
        console.error('Assessment exercises error:', error);
        this.toaster.error('Değerlendirme egzersizleri yüklenirken hata oluştu', 3000);
        this.loading.set(false);
      }
    });
  }

  startExercise(index: number): void {
    const exercise = this.exercises()[index];

    // Assessment exercises are single-attempt within the current assessment.
    // Do not send a second start request for an already completed exercise;
    // the API correctly rejects that request because it would create a
    // duplicate result for the same attempt.
    if (!exercise || exercise.completed) {
      return;
    }

    // Navigate to universal player for ALL exercises including Comprehension
    this.router.navigate(['/student/exercises/universal-player', exercise.id], {
      queryParams: {
        assessmentMode: 'true',
        assessmentStep: index + 1,
        assessmentAttemptId: this.assessmentAttemptId(),
        assessmentPhase: this.assessmentPhase(),
        assessmentProgramProgressId: this.programProgressId(),
        returnUrl: this.assessmentReturnUrl()
      },
      state: {
        assessmentMode: true,
        assessmentStep: index + 1,
        assessmentAttemptId: this.assessmentAttemptId(),
        assessmentPhase: this.assessmentPhase(),
        assessmentProgramProgressId: this.programProgressId(),
        returnUrl: this.assessmentReturnUrl()
      }
    });
  }



  completedCount = computed(() => {
    return this.exercises().filter(e => e.completed).length;
  });

  progress = computed(() => {
    const total = this.exercises().length;
    return total > 0 ? (this.completedCount() / total) * 100 : 0;
  });



  calculateLevel(): void {
    this.calculating.set(true);

    this.assessmentService.calculateLevel([], this.assessmentAttemptId() ?? undefined).subscribe({
      next: (data: any) => {
        if (data) {
          this.result.set(data);
          this.showResult.set(true);
        } else {
          this.toaster.error('Seviye hesaplanamadı');
        }
        this.calculating.set(false);
      },
      error: (error) => {
        if (error.error?.code === 'Assessment.BaselineDuringTraining') {
          this.calculating.set(false);
          this.router.navigate(['/student/dashboard']);
          return;
        }
        console.error('Calculate level error:', error);

        // Check if it's because exercises not completed
        if (error.status === 400) {
          this.toaster.error('Lütfen önce tüm egzersizleri tamamla', 3000);
        } else {
          this.toaster.error('Seviye hesaplanırken hata oluştu', 3000);
        }

        this.calculating.set(false);
      }
    });
  }

  private assessmentReturnUrl(): string {
    return `/student/assessment?phase=${this.assessmentPhase()}`
      + (this.programProgressId() ? `&programProgressId=${encodeURIComponent(this.programProgressId()!)}` : '');
  }

  goToDashboard(): void {
    this.router.navigate(['/student/dashboard']);
  }
  getIconForType(typeName: string): string {
    switch (typeName) {
      case 'Comprehension': return 'menu_book';
      case 'Tachistoscope': return 'flash_on';
      case 'VisualExpansion': return 'visibility';
      case 'Fixation': return 'my_location';
      case 'Focus': return 'center_focus_strong'; // Legacy fallback
      default: return 'assignment';
    }
  }

  getExerciseTypeLabel(typeName: string): string {
    switch (typeName) {
      case 'Comprehension': return 'Okuduğunu Anlama';
      case 'Tachistoscope': return 'Hızlı Algı';
      case 'VisualExpansion': return 'Görsel Genişleme';
      case 'Fixation': return 'Göz Sabitleme';
      case 'Focus': return 'Odaklanma';
      default: return exerciseTypeLabel(typeName);
    }
  }

  readonly displayTitle = exerciseTitleLabel;
  readonly difficulty = difficultyLabel;

  getPhaseLabel(): string {
    switch (this.assessmentPhase()) {
      case 1: return 'Seviye Tespit';
      case 2: return 'Eğitim Sonrası Değerlendirme';
      case 3: return 'Kalıcılık Değerlendirmesi';
      case 4: return 'Transfer Değerlendirmesi';
      default: return 'Değerlendirme';
    }
  }

  private getRequestedPhase(): number {
    const phase = Number(this.route.snapshot.queryParamMap.get('phase'));
    return Number.isInteger(phase) && phase >= 1 && phase <= 4 ? phase : 1;
  }

  private formVersionForPhase(): string {
    const phaseNames: Record<number, string> = {
      1: 'baseline',
      2: 'posttraining',
      3: 'retention',
      4: 'transfer'
    };
    return `tr-${phaseNames[this.assessmentPhase()] ?? 'baseline'}-v1`;
  }
}
