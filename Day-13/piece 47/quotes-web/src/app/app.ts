import { Component } from '@angular/core';
import { QuoteList } from './quotes/quote-list';

@Component({
  selector: 'app-root',
  imports: [QuoteList],
  template: '<app-quote-list />',
})
export class App {}
