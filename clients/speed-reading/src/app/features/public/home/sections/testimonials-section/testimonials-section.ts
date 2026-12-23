import { Component, Input, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { DEFAULT_HOME_PAGE_CONTENT, HomeApproachContent, HomePageContent, HomeSectionHeading } from '../../home-page-content';

type ApproachContent = HomeSectionHeading & { items: HomeApproachContent[] };

@Component({
  selector: 'app-testimonials-section',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './testimonials-section.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './testimonials-section.scss'
})
export class TestimonialsSectionComponent {
  @Input() content: ApproachContent = DEFAULT_HOME_PAGE_CONTENT.approach;
  @Input() testimonialsContent: HomePageContent['testimonials'] = DEFAULT_HOME_PAGE_CONTENT.testimonials;
  @Input() showApproach = true;
  @Input() showTestimonials = false;
}
